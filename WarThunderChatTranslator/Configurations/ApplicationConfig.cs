using ABI.Windows.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI;

namespace WarThunderChatTranslator.Configurations
{

    static class ApplicationConfig
    {
        static ApplicationDataContainer localSettings = Windows.Storage.ApplicationData.Current.LocalSettings;

        public static bool UnifiedTextOpacity => GetSettings("UnifiedTextOpacity") == "true";
        public static int TextOpacityPercent =>
            int.TryParse(GetSettings("TextOpacityPercent"), out int value) ? Math.Clamp(value, 0, 100) : 100;

        public static void SaveSettings(String Key,String Value)
        {
            localSettings.Values[Key] = Value;
        }
        
        public static void Remove(string key) => localSettings.Values.Remove(key);

        public static string GetSettings(String Key)
        {
            return localSettings.Values[Key] as string;
        }
    }
}
