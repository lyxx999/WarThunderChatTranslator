using System;
using System.Runtime.InteropServices;

namespace WarThunderChatTranslator.Helpers
{
    internal static class TrayMenuTheme
    {
        // On older builds ordinal 135 has a different signature.
        private static bool supported = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362);

        internal static void Refresh()
        {
            if (!supported) return;

            try
            {
                RefreshImmersiveColorPolicyState();
                // Opt in to Windows app colors without forcing dark mode.
                const int allowDark = 1;
                SetPreferredAppMode(allowDark);
                FlushMenuThemes();
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
            {
                // These undocumented exports are optional. Keep the default native menu.
                supported = false;
            }
        }

        [DllImport("uxtheme.dll", EntryPoint = "#104", ExactSpelling = true)]
        private static extern bool RefreshImmersiveColorPolicyState();

        [DllImport("uxtheme.dll", EntryPoint = "#135", ExactSpelling = true)]
        private static extern int SetPreferredAppMode(int mode);

        [DllImport("uxtheme.dll", EntryPoint = "#136", ExactSpelling = true)]
        private static extern void FlushMenuThemes();
    }
}
