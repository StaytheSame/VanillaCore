using System;
using System.Globalization;

namespace VanillaCore;

internal sealed class BanArguments
{
    internal string Target;
    internal uint Minutes;
    internal string Reason = "Banned by an administrator";

    internal static bool TryParse(string args, out BanArguments result)
    {
        result = null;
        string text = (args ?? "").Trim();
        if (text.Length == 0) return false;
        int offset = 0;
        string name;
        if (text[0] == '"')
        {
            int end = text.IndexOf('"', 1);
            if (end < 0 || (end + 1 < text.Length && !char.IsWhiteSpace(text[end + 1]))) return false;
            name = text.Substring(1, end - 1).Trim();
            offset = end + 1;
        }
        else
        {
            while (offset < text.Length && !char.IsWhiteSpace(text[offset])) offset++;
            name = text.Substring(0, offset);
        }
        if (name.Length == 0 || name.Contains("\"") || name.Contains("/")) return false;
        var parsed = new BanArguments { Target = name };
        string remaining = text.Substring(offset).Trim();
        if (remaining.Length > 0)
        {
            int split = 0;
            while (split < remaining.Length && !char.IsWhiteSpace(remaining[split])) split++;
            if (!uint.TryParse(remaining.Substring(0,split), NumberStyles.None, CultureInfo.InvariantCulture,
                out parsed.Minutes) || parsed.Minutes > 525600) return false;
            if (split < remaining.Length) parsed.Reason = remaining.Substring(split).Trim();
        }
        result = parsed;
        return true;
    }
}
