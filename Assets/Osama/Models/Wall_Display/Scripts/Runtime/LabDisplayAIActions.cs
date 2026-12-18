using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using AIInstructor;
using UnityEngine;

namespace AutoLab
{
    /// <summary>
    /// Add next to LabDisplay. Gives the AI instructor these actions:
    ///   run_diagnostic (target: engine / transmission / brakes / airbag / bcm)
    ///   ecu_update
    ///   display_tab    (target: overview / diagnostics / live data / ecu update / training)
    /// and tells the AI the current display state (OBD, live data, results) in every request.
    /// </summary>
    [RequireComponent(typeof(LabDisplay))]
    [DisallowMultipleComponent]
    public class LabDisplayAIActions : MonoBehaviour, IAvatarActionProvider
    {
        public LabDisplay display;
        [Tooltip("run_diagnostic finishes when the check is done (next actions wait for it).")]
        public bool waitForDiagnostic = true;
        [Tooltip("Include live data and results in the AI prompt so it can answer questions about them.")]
        public bool shareStateWithAI = true;

        static readonly string[] k_Actions = { "run_diagnostic", "diagnose", "check_system", "ecu_update", "software_update", "display_tab", "show_tab" };
        public IEnumerable<string> ActionNames => k_Actions;

        void Awake() { if (display == null) display = GetComponent<LabDisplay>(); }
        void OnEnable() { AvatarActionProviders.Register(this); }
        void OnDisable() { AvatarActionProviders.Unregister(this); }

        // ------------------------------------------------------------------ execution
        public void Execute(AvatarCommand c, Action<ActionResult, string> done)
        {
            if (display == null) { done(ActionResult.Failed, "no LabDisplay"); return; }
            string a = c.action.Trim().ToLowerInvariant();
            switch (a)
            {
                case "run_diagnostic":
                case "diagnose":
                case "check_system":
                {
                    int s = display.FindSystem(c.target);
                    if (s < 0) { done(ActionResult.Failed, "unknown system '" + c.target + "'"); return; }
                    if (!display.RunDiagnostic(s)) { done(ActionResult.Failed, "OBD not connected to the car"); return; }
                    if (waitForDiagnostic) StartCoroutine(WaitDiag(s, done));
                    else done(ActionResult.Completed, null);
                    return;
                }
                case "ecu_update":
                case "software_update":
                    display.ShowTab(LabDisplay.Tab.EcuUpdate);
                    if (display.EcuStatus == LabDisplay.EcuState.Running) done(ActionResult.Completed, "running");
                    else done(display.EcuStatus == LabDisplay.EcuState.Failed ? ActionResult.Failed : ActionResult.Completed, null);
                    return;
                case "display_tab":
                case "show_tab":
                {
                    int t = TabIndex(c.target);
                    if (t < 0) { done(ActionResult.Failed, "unknown tab '" + c.target + "'"); return; }
                    if (t == (int)LabDisplay.Tab.EcuUpdate && display.EcuStatus == LabDisplay.EcuState.Running) { done(ActionResult.Completed, null); return; }
                    display.ShowTab(t);
                    done(ActionResult.Completed, null);
                    return;
                }
            }
            done(ActionResult.Failed, "unknown action");
        }

        IEnumerator WaitDiag(int s, Action<ActionResult, string> done)
        {
            yield return null;
            while (display.DiagnosingSystem == s) yield return null;
            if (display.IsChecked(s)) done(ActionResult.Completed, display.systems[s].Worst.ToString());
            else done(ActionResult.Interrupted, "check aborted");
        }

        static int TabIndex(string t)
        {
            string n = Norm(t);
            if (n.Contains("diag")) return 1;
            if (n.Contains("live") || n.Contains("data")) return 2;
            if (n.Contains("ecu") || n.Contains("update") || n.Contains("software")) return 3;
            if (n.Contains("train")) return 4;
            if (n.Contains("over") || n.Contains("home") || n.Length == 0) return 0;
            return -1;
        }

        static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder();
            foreach (var ch in s.ToLowerInvariant()) if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            return sb.ToString();
        }

        // ------------------------------------------------------------------ prompt
        public string PromptHelp
        {
            get
            {
                if (display == null) return "";
                var sb = new StringBuilder();
                var ids = new List<string>();
                foreach (var s in display.systems) ids.Add(s.id);
                sb.AppendLine("Lab wall display actions (you control the diagnostic display on the wall):");
                sb.AppendLine("- {\"action\":\"run_diagnostic\",\"target\":\"SYSTEM\"}  run a check, SYSTEM = " + string.Join(", ", ids) + ". Needs the OBD scanner connected to the car.");
                sb.AppendLine("- {\"action\":\"ecu_update\"}  start the ECU software update (" + Mathf.RoundToInt(display.ecuUpdateDuration) + " s) on the display.");
                sb.AppendLine("- {\"action\":\"display_tab\",\"target\":\"TAB\"}  TAB = overview, diagnostics, live data, ecu update, training.");
                sb.AppendLine("If the user asks for a check but the OBD is not connected, explain they must grab the OBD scanner and bring it to the car first.");
                if (shareStateWithAI) AppendState(sb);
                return sb.ToString();
            }
        }

        void AppendState(StringBuilder sb)
        {
            var ci = CultureInfo.InvariantCulture;
            sb.Append("Current display state: OBD scanner ");
            sb.AppendLine(display.ObdConnected ? "connected to the car." : display.ObdActive ? "active but NOT connected to the car." : "inactive (nobody has picked it up).");

            switch (display.EcuStatus)
            {
                case LabDisplay.EcuState.Running: sb.AppendLine("ECU update: running, " + Mathf.FloorToInt(display.EcuProgress * 100f) + "%."); break;
                case LabDisplay.EcuState.Done: sb.AppendLine("ECU update: completed, software " + display.toVersion + " installed."); break;
                case LabDisplay.EcuState.Failed: sb.AppendLine("ECU update: failed."); break;
                default: sb.AppendLine("ECU update: not started (current " + display.fromVersion + ", available " + display.toVersion + ")."); break;
            }

            if (!display.ObdConnected) return;
            sb.AppendLine("Live data: engine " + Mathf.RoundToInt(display.Rpm).ToString(ci) + " rpm, coolant " + Mathf.RoundToInt(display.CoolantTemp) +
                          " C, speed " + Mathf.RoundToInt(display.Speed) + " km/h, brake pressure " + display.BrakePressure.ToString("0.0", ci) + " bar.");
            for (int i = 0; i < display.systems.Count; i++)
            {
                var s = display.systems[i];
                if (display.DiagnosingSystem == i) { sb.AppendLine(s.displayName + ": check running."); continue; }
                if (!display.IsChecked(i)) { sb.AppendLine(s.displayName + ": not checked."); continue; }
                var parts = new List<string>();
                foreach (var it in s.items)
                    if (it != null) parts.Add(it.name + " = " + it.value + (it.status == DiagStatus.OK ? "" : " (" + it.status.ToString().ToUpperInvariant() + (string.IsNullOrEmpty(it.dtcCode) ? "" : " " + it.dtcCode) + ")"));
                sb.AppendLine(s.displayName + " [" + s.Worst + "]: " + string.Join("; ", parts) + ".");
            }
        }
    }
}
