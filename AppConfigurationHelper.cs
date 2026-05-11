using System.Collections.Generic;
using System.Configuration;

namespace CPW.MainInstaller
{
    /// <summary>
    /// Leitura e gravação de &lt;appSettings&gt; no MainInstraller.exe.config (lado do executável).
    /// </summary>
    public static class AppConfigurationHelper
    {
        public static string Get(string key, string defaultValue = "")
        {
            return ConfigurationManager.AppSettings[key] ?? defaultValue;
        }

        public static void Set(string key, string value)
        {
            System.Configuration.Configuration config =
                ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.None);
            if (config.AppSettings.Settings[key] == null)
                config.AppSettings.Settings.Add(key, value ?? "");
            else
                config.AppSettings.Settings[key].Value = value ?? "";
            config.Save(ConfigurationSaveMode.Modified);
            ConfigurationManager.RefreshSection("appSettings");
        }

        public static void SaveBatch(IReadOnlyDictionary<string, string> values)
        {
            System.Configuration.Configuration config =
                ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.None);
            foreach (var kv in values)
            {
                string v = kv.Value ?? "";
                if (config.AppSettings.Settings[kv.Key] == null)
                    config.AppSettings.Settings.Add(kv.Key, v);
                else
                    config.AppSettings.Settings[kv.Key].Value = v;
            }
            config.Save(ConfigurationSaveMode.Modified);
            ConfigurationManager.RefreshSection("appSettings");
        }
    }
}
