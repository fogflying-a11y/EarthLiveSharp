using System;
using System.Configuration;
using System.Diagnostics;
using System.Windows.Forms;

namespace EarthLiveSharp
{
    public static class Cfg
    {
        public static string version;
        public static string satellite;
        public static string image_folder;
        public static int interval;
        public static bool autostart;
        public static bool setwallpaper;
        public static int size;
        public static int zoom;
        public static string cloud_name;
        public static string api_key;
        public static string api_secret;
        public static int source_selection;
        public static bool saveTexture;
        public static string saveDirectory;
        public static string source_order;
        public static string custom_mirror_url;
        public static int request_timeout_sec;
        public static int max_concurrency;
        public static string wallpaper_format;

        private static string GetSetting(AppSettingsSection app, string key, string defaultValue)
        {
            if (app.Settings[key] != null && app.Settings[key].Value != null)
            {
                return app.Settings[key].Value;
            }
            return defaultValue;
        }

        private static void SetSetting(AppSettingsSection app, string key, string value)
        {
            if (app.Settings[key] != null)
            {
                app.Settings[key].Value = value;
            }
            else
            {
                app.Settings.Add(key, value);
            }
        }

        public static void Load()
        {
            try
            {
                Configuration config = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.None);
                AppSettingsSection app = config.AppSettings;
                version = GetSetting(app, "version", "v3.25");
                satellite = GetSetting(app, "satellite", "Himawari8");
                image_folder = GetSetting(app, "image_folder", "");
                interval = Convert.ToInt32(GetSetting(app, "interval", "20"));
                autostart = Convert.ToBoolean(GetSetting(app, "autostart", "false"));
                setwallpaper = Convert.ToBoolean(GetSetting(app, "setwallpaper", "true"));
                size = Convert.ToInt32(GetSetting(app, "size", "1"));
                zoom = Convert.ToInt32(GetSetting(app, "zoom", "100"));
                cloud_name = GetSetting(app, "cloud_name", "demo");
                api_key = GetSetting(app, "api_key", "");
                api_secret = GetSetting(app, "api_secret", "");
                source_selection = Convert.ToInt16(GetSetting(app, "source_selection", "0"));
                saveTexture = Convert.ToBoolean(GetSetting(app, "saveTexture", "false"));
                saveDirectory = GetSetting(app, "saveDirectory", "selected Directory");
                source_order = GetSetting(app, "source_order", "himawari_asia,himawari_nict,himawari_rammb,goes18_noaa,goes19_noaa");
                custom_mirror_url = GetSetting(app, "custom_mirror_url", "");
                request_timeout_sec = Convert.ToInt32(GetSetting(app, "request_timeout_sec", "15"));
                if (request_timeout_sec < 3) request_timeout_sec = 3;
                max_concurrency = Convert.ToInt32(GetSetting(app, "max_concurrency", "6"));
                if (max_concurrency < 1) max_concurrency = 1;
                if (max_concurrency > 16) max_concurrency = 16;
                wallpaper_format = GetSetting(app, "wallpaper_format", "png").ToLowerInvariant();
                if (wallpaper_format != "bmp" && wallpaper_format != "png" && wallpaper_format != "jpg")
                {
                    wallpaper_format = "png";
                }
            }
            catch (Exception e)
            {
                Trace.WriteLine(e.Message);
                MessageBox.Show("Configure error!");
                throw;
            }
        }
        public static void Save()
        {
            Configuration config = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.None);
            AppSettingsSection app = config.AppSettings;
            SetSetting(app, "satellite", satellite);
            SetSetting(app, "image_folder", image_folder);
            SetSetting(app, "interval", interval.ToString());
            SetSetting(app, "autostart", autostart.ToString());
            SetSetting(app, "setwallpaper", setwallpaper.ToString());
            SetSetting(app, "size", size.ToString());
            SetSetting(app, "cloud_name", cloud_name);
            SetSetting(app, "api_key", api_key);
            SetSetting(app, "api_secret", api_secret);
            SetSetting(app, "source_selection", source_selection.ToString());
            SetSetting(app, "zoom", zoom.ToString());
            SetSetting(app, "saveTexture", saveTexture.ToString());
            SetSetting(app, "saveDirectory", saveDirectory);
            SetSetting(app, "source_order", source_order);
            SetSetting(app, "custom_mirror_url", custom_mirror_url);
            SetSetting(app, "request_timeout_sec", request_timeout_sec.ToString());
            SetSetting(app, "max_concurrency", max_concurrency.ToString());
            SetSetting(app, "wallpaper_format", wallpaper_format);
            config.Save();
        }
    }
}
