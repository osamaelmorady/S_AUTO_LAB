
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class AutomotiveDisplayUI : MonoBehaviour
{
    private Canvas canvas;
    private Font font;

    private Color background = new Color(0.015f, 0.035f, 0.07f);
    private Color panelColor = new Color(0.02f, 0.07f, 0.13f);
    private Color cyan = new Color(0f, 0.75f, 1f);
    private Color blue = new Color(0.02f, 0.35f, 0.85f);
    private Color green = new Color(0.0f, 0.9f, 0.35f);
    private Color white = Color.white;
    private Color gray = new Color(0.65f, 0.75f, 0.85f);

    private TextMeshProUGUI rpmText;
    private TextMeshProUGUI speedText;
    private TextMeshProUGUI tempText;
    private TextMeshProUGUI updateText;

    private Slider updateSlider;

    void Start()
    {
        CreateCanvas();
        CreateHeader();
        CreateVehiclePanel();
        CreateVehicleStatusPanel();
        CreateECUUpdatePanel();
        CreateLiveDataPanel();
        CreateFaultPanel();
    }

    void CreateCanvas()
    {
        GameObject canvasObject = new GameObject("Automotive Display Canvas");

        canvasObject.transform.SetParent(transform, false);

        canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;

        canvasObject.AddComponent<CanvasScaler>();
        canvasObject.AddComponent<GraphicRaycaster>();

        RectTransform rect = canvas.GetComponent<RectTransform>();

        rect.sizeDelta = new Vector2(1920, 900);

        // Physical display dimensions in Unity meters
        rect.localScale = Vector3.one * 0.001f;

        Image bg = CreatePanel(
            canvas.transform,
            "Background",
            0, 0, 1920, 900,
            background
        );

        bg.transform.SetAsFirstSibling();
    }

    Image CreatePanel(
        Transform parent,
        string name,
        float x,
        float y,
        float width,
        float height,
        Color color)
    {
        GameObject obj = new GameObject(name);

        obj.transform.SetParent(parent, false);

        RectTransform rect = obj.AddComponent<RectTransform>();

        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);

        rect.pivot = new Vector2(0.5f, 0.5f);

        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, height);

        Image image = obj.AddComponent<Image>();
        image.color = color;

        return image;
    }

    TextMeshProUGUI CreateText(
        Transform parent,
        string name,
        string content,
        float x,
        float y,
        float width,
        float height,
        int fontSize,
        Color color,
        TextAlignmentOptions alignment = TextAlignmentOptions.Left)
    {
        GameObject obj = new GameObject(name);

        obj.transform.SetParent(parent, false);

        RectTransform rect = obj.AddComponent<RectTransform>();

        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);

        rect.pivot = new Vector2(0.5f, 0.5f);

        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, height);

        TextMeshProUGUI text = obj.AddComponent<TextMeshProUGUI>();

        text.text = content;
        text.fontSize = fontSize;
        text.color = color;
        text.alignment = alignment;
        text.fontStyle = FontStyles.Normal;

        text.enableAutoSizing = false;
        text.overflowMode = TextOverflowModes.Ellipsis;

        return text;
    }

    void CreateHeader()
    {
        CreatePanel(
            canvas.transform,
            "Header",
            0, 370, 1920, 160,
            panelColor
        );

        CreateText(
            canvas.transform,
            "Title",
            "S_AUTO_LAB",
            -700, 390, 400, 60,
            42, cyan
        );

        CreateText(
            canvas.transform,
            "Subtitle",
            "AUTOMOTIVE TRAINING LAB",
            -700, 345, 400, 35,
            20, gray
        );

        string[] tabs =
        {
            "OVERVIEW",
            "DIAGNOSTICS",
            "LIVE DATA",
            "ECU UPDATE",
            "TRAINING"
        };

        for (int i = 0; i < tabs.Length; i++)
        {
            int index = i;

            Button button = CreateButton(
                canvas.transform,
                tabs[i],
                -200 + (i * 230),
                370,
                210,
                100
            );

            button.onClick.AddListener(() =>
            {
                Debug.Log("Selected section: " + tabs[index]);
            });
        }

        CreateText(
            canvas.transform,
            "Clock",
            "10:24",
            780, 390, 180, 50,
            36, white,
            TextAlignmentOptions.Center
        );

        CreateText(
            canvas.transform,
            "Date",
            "MON, DEC 14",
            780, 345, 180, 35,
            18, gray,
            TextAlignmentOptions.Center
        );
    }

    Button CreateButton(
        Transform parent,
        string label,
        float x,
        float y,
        float width,
        float height)
    {
        Image image = CreatePanel(
            parent,
            label + "_Button",
            x, y, width, height,
            blue
        );

        Button button = image.gameObject.AddComponent<Button>();

        CreateText(
            image.transform,
            label + "_Text",
            label,
            0, 0, width - 10, height - 10,
            22, white,
            TextAlignmentOptions.Center
        );

        return button;
    }

    void CreateVehiclePanel()
    {
        CreatePanel(
            canvas.transform,
            "Vehicle Visualization",
            -550, -80, 650, 400,
            panelColor
        );

        CreateText(
            canvas.transform,
            "Vehicle Title",
            "VEHICLE SYSTEM MAP",
            -550, 90, 600, 50,
            30, cyan,
            TextAlignmentOptions.Center
        );

        CreateText(
            canvas.transform,
            "Vehicle Placeholder",
            "[ 3D VEHICLE MODEL ]",
            -550, -100, 600, 200,
            36, gray,
            TextAlignmentOptions.Center
        );

        CreateText(
            canvas.transform,
            "Vehicle Hint",
            "ECU NETWORK VISUALIZATION",
            -550, -270, 600, 40,
            20, cyan,
            TextAlignmentOptions.Center
        );
    }

    void CreateVehicleStatusPanel()
    {
        CreatePanel(
            canvas.transform,
            "Vehicle Status Panel",
            100, -80, 480, 400,
            panelColor
        );

        CreateText(
            canvas.transform,
            "Vehicle Status Title",
            "VEHICLE STATUS",
            100, 90, 440, 50,
            30, cyan,
            TextAlignmentOptions.Center
        );

        CreateText(
            canvas.transform,
            "Fault Status",
            "✓  NO ACTIVE FAULTS",
            100, 30, 440, 50,
            28, green,
            TextAlignmentOptions.Center
        );

        string[] modules =
        {
            "Engine (ECM)",
            "Transmission (TCM)",
            "Brakes (ABS/ESC)",
            "Airbag (SRS)",
            "Body Control (BCM)"
        };

        for (int i = 0; i < modules.Length; i++)
        {
            CreateText(
                canvas.transform,
                "Module_" + i,
                modules[i] + "      ✓",
                100, -40 - (i * 55), 420, 45,
                22, green
            );
        }
    }

    void CreateECUUpdatePanel()
    {
        CreatePanel(
            canvas.transform,
            "ECU Update Panel",
            620, 100, 500, 250,
            panelColor
        );

        CreateText(
            canvas.transform,
            "ECU Update Title",
            "ECU UPDATE",
            620, 190, 450, 50,
            30, cyan,
            TextAlignmentOptions.Center
        );

        updateText = CreateText(
            canvas.transform,
            "Update Status",
            "Programming ECU... 72%",
            620, 120, 450, 40,
            24, white,
            TextAlignmentOptions.Center
        );

        GameObject sliderObject = new GameObject("ECU Progress");

        sliderObject.transform.SetParent(canvas.transform, false);

        RectTransform rect = sliderObject.AddComponent<RectTransform>();

        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);

        rect.anchoredPosition = new Vector2(620, 50);
        rect.sizeDelta = new Vector2(400, 25);

        updateSlider = sliderObject.AddComponent<Slider>();

        updateSlider.minValue = 0;
        updateSlider.maxValue = 100;
        updateSlider.value = 72;

        Image backgroundImage =
            sliderObject.AddComponent<Image>();

        backgroundImage.color = blue;

        CreateText(
            canvas.transform,
            "Update Step",
            "STEP 3 / 4 : WRITING SOFTWARE",
            620, -20, 450, 40,
            20, gray,
            TextAlignmentOptions.Center
        );
    }

    void CreateLiveDataPanel()
    {
        CreatePanel(
            canvas.transform,
            "Live Data Panel",
            620, -220, 500, 250,
            panelColor
        );

        CreateText(
            canvas.transform,
            "Live Data Title",
            "LIVE DATA",
            620, -130, 450, 50,
            30, cyan,
            TextAlignmentOptions.Center
        );

        rpmText = CreateText(
            canvas.transform,
            "RPM",
            "Engine RPM : 2450 rpm",
            620, -190, 450, 40,
            24, white
        );

        speedText = CreateText(
            canvas.transform,
            "Speed",
            "Vehicle Speed : 60 km/h",
            620, -240, 450, 40,
            24, white
        );

        tempText = CreateText(
            canvas.transform,
            "Coolant Temperature",
            "Coolant Temp : 87 °C",
            620, -290, 450, 40,
            24, white
        );
    }

    void CreateFaultPanel()
    {
        CreatePanel(
            canvas.transform,
            "Fault Code Panel",
            -550, -360, 650, 120,
            panelColor
        );

        CreateText(
            canvas.transform,
            "Fault Code Title",
            "ACTIVE FAULT CODES : 0",
            -550, -325, 600, 40,
            28, green,
            TextAlignmentOptions.Center
        );

        CreateText(
            canvas.transform,
            "Fault Code Message",
            "✓ NO DTCS FOUND",
            -550, -385, 600, 40,
            24, white,
            TextAlignmentOptions.Center
        );
    }

    // Public methods for updating the display
    public void UpdateLiveData(float rpm, float speed, float temperature)
    {
        if (rpmText != null)
            rpmText.text = $"Engine RPM : {rpm:F0} rpm";

        if (speedText != null)
            speedText.text = $"Vehicle Speed : {speed:F0} km/h";

        if (tempText != null)
            tempText.text = $"Coolant Temp : {temperature:F1} °C";
    }

    public void UpdateECUProgress(float progress)
    {
        progress = Mathf.Clamp(progress, 0, 100);

        if (updateSlider != null)
            updateSlider.value = progress;

        if (updateText != null)
            updateText.text = $"Programming ECU... {progress:F0}%";
    }
}
