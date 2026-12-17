using System;
using System.Collections.Generic;
using System.Text;

namespace AIAssistant
{
    /// <summary>Text helpers for text-to-speech: cleanup, language detection and chunking.</summary>
    public static class SpeechTextUtility
    {
        /// <summary>Removes markdown symbols and collapses whitespace so they are not read aloud.</summary>
        public static string CleanForSpeech(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;

            StringBuilder sb = new StringBuilder(text.Length);
            bool lastWasSpace = false;
            foreach (char c in text)
            {
                if (c == '*' || c == '#' || c == '`' || c == '_' || c == '|' || c == '>')
                    continue;

                if (char.IsWhiteSpace(c))
                {
                    if (c == '\n')
                    {
                        // Keep line breaks as sentence boundaries.
                        if (sb.Length > 0 && sb[sb.Length - 1] != '\n') sb.Append('\n');
                    }
                    else if (!lastWasSpace)
                    {
                        sb.Append(' ');
                    }
                    lastWasSpace = true;
                    continue;
                }

                sb.Append(c);
                lastWasSpace = false;
            }
            return sb.ToString().Trim();
        }

        public static bool IsMostlyArabic(string text)
        {
            int arabic = 0, latin = 0;
            foreach (char c in text)
            {
                if ((c >= '\u0600' && c <= '\u06FF') || (c >= '\u0750' && c <= '\u077F') ||
                    (c >= '\uFB50' && c <= '\uFDFF') || (c >= '\uFE70' && c <= '\uFEFF'))
                    arabic++;
                else if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'))
                    latin++;
            }
            return arabic > latin;
        }

        /// <summary>
        /// Splits text into chunks of at most maxChars, preferring sentence boundaries, then word
        /// boundaries. Short sentences are merged to reduce the number of requests.
        /// </summary>
        public static List<string> SplitIntoChunks(string text, int maxChars)
        {
            List<string> chunks = new List<string>();
            StringBuilder current = new StringBuilder();

            foreach (string sentence in SplitSentences(text))
            {
                foreach (string piece in SplitLong(sentence, maxChars))
                {
                    if (current.Length > 0 && current.Length + 1 + piece.Length > maxChars)
                    {
                        chunks.Add(current.ToString());
                        current.Clear();
                    }
                    if (current.Length > 0) current.Append(' ');
                    current.Append(piece);
                }
            }

            if (current.Length > 0) chunks.Add(current.ToString());
            return chunks;
        }

        private static IEnumerable<string> SplitSentences(string text)
        {
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool atEnd = i == text.Length - 1;
                bool nextIsSpace = !atEnd && char.IsWhiteSpace(text[i + 1]);
                bool isBoundary =
                    c == '\n' ||
                    ((c == '.' || c == '!' || c == '?' || c == '\u061F' /* ؟ */ || c == ';') && (atEnd || nextIsSpace));

                if (!isBoundary) continue;

                string s = text.Substring(start, i - start + 1).Trim();
                if (s.Length > 0) yield return s;
                start = i + 1;
            }

            if (start < text.Length)
            {
                string rest = text.Substring(start).Trim();
                if (rest.Length > 0) yield return rest;
            }
        }

        private static IEnumerable<string> SplitLong(string sentence, int maxChars)
        {
            if (sentence.Length <= maxChars)
            {
                yield return sentence;
                yield break;
            }

            StringBuilder part = new StringBuilder();
            foreach (string word in sentence.Split(' '))
            {
                if (word.Length == 0) continue;

                if (word.Length > maxChars)
                {
                    if (part.Length > 0) { yield return part.ToString(); part.Clear(); }
                    for (int i = 0; i < word.Length; i += maxChars)
                        yield return word.Substring(i, Math.Min(maxChars, word.Length - i));
                    continue;
                }

                if (part.Length > 0 && part.Length + 1 + word.Length > maxChars)
                {
                    yield return part.ToString();
                    part.Clear();
                }
                if (part.Length > 0) part.Append(' ');
                part.Append(word);
            }

            if (part.Length > 0) yield return part.ToString();
        }
    }
}
