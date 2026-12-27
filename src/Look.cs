using System;
using Microsoft.Win32;

namespace AbletonManager
{
    /// <summary>
    /// How the program looks: the theme, its own scale and the glass — the three things every
    /// window measures and paints itself by. They used to be read once at startup, and a change
    /// in Settings asked for a restart. Now they are applied in place, and the windows are made
    /// anew over them (see Program.Rebuild).
    /// </summary>
    public static class Look
    {
        public const string System = "system", Light = "light", Dark = "dark";

        /// <summary>Whether these settings ask for the dark theme — with "system", whatever
        /// Windows has for programs.</summary>
        public static bool WantsDark(Settings s)
        {
            return s.Appearance == Dark || s.Appearance != Light && !WindowsIsLight();
        }

        public static bool WindowsIsLight()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(
                           @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k != null ? k.GetValue("AppsUseLightTheme") : null;
                    return v is int && (int)v != 0;
                }
            }
            catch { return false; }
        }

        /// <summary>
        /// The glass goes with the dark theme only. GDI writes text with no alpha, and over
        /// acrylic DWM adds it to what is behind: light letters stay light, dark ones vanish —
        /// the typing fields among them, which Windows draws itself.
        /// </summary>
        static bool WantsGlass(Settings s) { return !s.DisableGlass && Glass.Supported() && WantsDark(s); }

        /// <summary>What is on the screen is already what the settings ask for.</summary>
        public static bool Matches(Settings s)
        {
            return Theme.Dark == WantsDark(s)
                && Glass.Enabled == WantsGlass(s)
                && (int)Math.Round(Theme.Zoom * 100f) == s.UiScale;
        }

        /// <summary>Set the measures and the colours. Windows made before this keep the old
        /// ones and have to be made anew.</summary>
        public static void Apply(Settings s)
        {
            Glass.Enabled = WantsGlass(s);
            Theme.Use(WantsDark(s), s.UiScale / 100f);
            Tips.Reset();
        }
    }
}
