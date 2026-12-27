using System.Text;

namespace AbletonManager
{
    /// <summary>
    /// A query typed with the other keyboard layout on: "ишем" is "bitv", the same keys. For
    /// somebody who writes in Russian and names projects in English that is every second
    /// search, and the answer to it used to be "nothing found".
    /// </summary>
    public static class Layouts
    {
        const string Ru = "йцукенгшщзхъфывапролджэячсмитьбюё";
        const string En = "qwertyuiop[]asdfghjkl;'zxcvbnm,.`";

        /// <summary>The same keys in the other layout; null when there is nothing to
        /// swap.</summary>
        public static string Swap(string q)
        {
            bool ru = false;
            foreach (char c in q) if (Ru.IndexOf(char.ToLowerInvariant(c)) >= 0) { ru = true; break; }
            string from = ru ? Ru : En, to = ru ? En : Ru;
            StringBuilder sb = new StringBuilder(q.Length);
            bool any = false;
            foreach (char c in q)
            {
                int i = from.IndexOf(char.ToLowerInvariant(c));
                if (i >= 0) any = true;
                sb.Append(i >= 0 ? to[i] : c);
            }
            return any ? sb.ToString() : null;
        }
    }
}
