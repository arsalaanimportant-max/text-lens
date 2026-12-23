using System;
using System.Collections;
using System.Collections.Generic;

namespace TextLens
{
    internal sealed class RewritePlan
    {
        private readonly List<string> shorter, longer;

        internal RewritePlan(IDictionary<string, object> response)
        {
            shorter = ReadLevels(response, "shorter");
            longer = ReadLevels(response, "longer");
        }

        internal int Shortest { get { return -shorter.Count; } }
        internal int MostDetailed { get { return longer.Count; } }

        internal int Clamp(int depth)
        {
            return Math.Max(Shortest, Math.Min(MostDetailed, depth));
        }

        internal string At(int depth)
        {
            return depth < 0 ? shorter[-depth - 1] : longer[depth - 1];
        }

        private static List<string> ReadLevels(IDictionary<string, object> response, string key)
        {
            object value;
            if (response == null || !response.TryGetValue(key, out value) || !(value is IList))
                throw new InvalidOperationException("Gemini couldn’t determine rewrite levels. Scroll to try again.");
            var levels = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object item in (IList)value)
            {
                string level = item as string;
                if (String.IsNullOrWhiteSpace(level))
                    throw new InvalidOperationException("Gemini returned an invalid rewrite level. Scroll to try again.");
                level = level.Trim();
                if (seen.Add(level)) levels.Add(level);
            }
            return levels;
        }
    }
}
