using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace EarthLiveSharp
{
    public static class Log
    {
        private static readonly object LockObj = new object();

        public static void Init(string logPath)
        {
            try
            {
                if (File.Exists(logPath))
                {
                    FileInfo fi = new FileInfo(logPath);
                    if (fi.Length > 1024 * 1024)
                    {
                        File.Delete(logPath);
                    }
                }
            }
            catch { }

            Trace.Listeners.Add(new TextWriterTraceListener(logPath));
            Trace.AutoFlush = true;
        }

        public static void Write(string message)
        {
            lock (LockObj)
            {
                Trace.WriteLine(string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}", DateTime.Now, message));
            }
        }
    }

    static class Program
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        private static void ConfigureNetwork()
        {
            try
            {
                // Enable TLS 1.2 (3072) and TLS 1.3 (12288) when supported
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
            }
            catch
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            }
            ServicePointManager.DefaultConnectionLimit = 16;
            ServicePointManager.Expect100Continue = false;
        }

        /// <summary>
        /// 应用程序的主入口点。
        /// </summary>
        [STAThread]
        static int Main(string[] args)
        {
            if (Environment.OSVersion.Version.Major >= 6) { SetProcessDPIAware(); }
            ConfigureNetwork();
            Log.Init(Application.StartupPath + @"\trace.log");

            bool runOnce = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--once", StringComparison.OrdinalIgnoreCase))
                    {
                        runOnce = true;
                    }
                }
            }

            try
            {
                Cfg.Load();
            }
            catch
            {
                return 1;
            }

            if (!runOnce && Cfg.source_selection == 0 && Cfg.cloud_name.Equals("demo"))
            {
                #if DEBUG

                #else
                DialogResult dr = MessageBox.Show("WARNING: it's recommended to get images from CDN. \n 注意：推荐使用CDN方式来抓取图片，以提高稳定性。", "EarthLiveSharp");
                if (dr == DialogResult.OK)
                {
                    Process.Start("https://github.com/bitdust/EarthLiveSharp/issues/32");
                }
                #endif
            }

            Cfg.image_folder = Application.StartupPath + @"\images";
            Cfg.Save();
            Scrap_wrapper.set_scraper();

            if (runOnce)
            {
                Scrap_wrapper.UpdateImage();
                bool ok = Scrap_wrapper.LastUpdateStatus == "success" || Scrap_wrapper.LastUpdateStatus == "same_image";
                if (ok && Cfg.setwallpaper && !string.IsNullOrEmpty(Scrap_wrapper.LastWallpaperPath))
                {
                    Wallpaper.Set(Scrap_wrapper.LastWallpaperPath);
                }
                Log.Write(string.Format("[--once] status={0} source={1}", Scrap_wrapper.LastUpdateStatus, Scrap_wrapper.ActiveSource));
                return ok ? 0 : 1;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new mainForm());
            return 0;
        }
    }

    public static class Scrap_wrapper
    {
        private static IScraper scraper;

        public static void set_scraper()
        {
            if (Cfg.source_selection == 2)
                scraper = new Scraper_bing();
            else
                scraper = new Scraper_himawari8();
        }

        public static void UpdateImage()
        {
            scraper.UpdateImage();
        }

        public static void ResetState()
        {
            scraper.ResetState();
        }

        public static void CleanCDN()
        {
            scraper.CleanCDN();
        }

        public static string LastUpdateStatus
        {
            get { return scraper != null ? scraper.LastUpdateStatus : ""; }
        }

        public static string ActiveSource
        {
            get { return scraper != null ? scraper.ActiveSource : ""; }
        }

        public static string LastWallpaperPath
        {
            get { return scraper != null ? scraper.LastWallpaperPath : ""; }
        }
    }

    interface IScraper
    {
        void UpdateImage();
        void ResetState();
        void CleanCDN();
        string LastUpdateStatus { get; }
        string ActiveSource { get; }
        string LastWallpaperPath { get; }
    }

    public class Scraper_himawari8 : IScraper
    {
        private static string lastImageKey = "";
        public string lastUpdateStatus = "";
        private string activeSource = "";
        private string lastWallpaperPath = "";

        public string LastUpdateStatus { get { return lastUpdateStatus; } }
        public string ActiveSource { get { return activeSource; } }
        public string LastWallpaperPath { get { return lastWallpaperPath; } }

        private List<string> GetOrderedSources()
        {
            List<string> list = new List<string>();
            bool hasCustom = !string.IsNullOrWhiteSpace(Cfg.custom_mirror_url);

            string raw = Cfg.source_order ?? "";
            string[] parts = raw.Split(new char[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string s = parts[i].Trim().ToLowerInvariant();
                if (!string.IsNullOrEmpty(s) && !list.Contains(s))
                {
                    list.Add(s);
                }
            }

            if (hasCustom && !list.Contains("custom_mirror"))
            {
                list.Insert(0, "custom_mirror");
            }

            if (list.Count == 0)
            {
                list.Add("himawari_asia");
                list.Add("himawari_nict");
                list.Add("himawari_rammb");
                list.Add("goes18_noaa");
                list.Add("goes19_noaa");
            }
            return list;
        }

        public void UpdateImage()
        {
            InitFolder();
            List<string> sources = GetOrderedSources();
            int timeoutMs = Cfg.request_timeout_sec * 1000;
            bool anyApiSucceeded = false;

            for (int i = 0; i < sources.Count; i++)
            {
                string src = sources[i];
                try
                {
                    string resultStatus = null;
                    if (src == "custom_mirror")
                    {
                        resultStatus = TryCustomMirror(timeoutMs, ref anyApiSucceeded);
                    }
                    else if (src == "himawari_asia")
                    {
                        resultStatus = TryNictCompatibleSource("https://himawari.asia/img", "himawari_asia", Cfg.source_selection == 1, timeoutMs, ref anyApiSucceeded);
                    }
                    else if (src == "himawari_nict")
                    {
                        resultStatus = TryNictCompatibleSource("https://himawari8-dl.nict.go.jp/himawari8/img", "himawari_nict", Cfg.source_selection == 1, timeoutMs, ref anyApiSucceeded);
                    }
                    else if (src == "himawari_rammb")
                    {
                        resultStatus = TryHimawariRammb(timeoutMs, ref anyApiSucceeded);
                    }
                    else if (src == "goes18_noaa")
                    {
                        resultStatus = TryNoaaGoes("GOES18", "goes18_noaa", timeoutMs, ref anyApiSucceeded);
                    }
                    else if (src == "goes19_noaa")
                    {
                        resultStatus = TryNoaaGoes("GOES19", "goes19_noaa", timeoutMs, ref anyApiSucceeded);
                    }
                    else
                    {
                        Log.Write("[skip] unknown source: " + src);
                        continue;
                    }

                    if (resultStatus != null)
                    {
                        activeSource = src;
                        lastUpdateStatus = resultStatus;
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Log.Write(string.Format("[{0}] failed: {1}", src, ex.Message));
                }
            }

            Log.Write("[update] all configured sources failed, keeping current wallpaper");
            lastUpdateStatus = anyApiSucceeded ? "download_failed" : "api_failed";
        }

        private string TryCustomMirror(int timeoutMs, ref bool anyApiSucceeded)
        {
            string url = (Cfg.custom_mirror_url ?? "").Trim();
            if (string.IsNullOrEmpty(url))
            {
                return null;
            }
            string lower = url.ToLowerInvariant();
            if (lower.EndsWith(".jpg") || lower.EndsWith(".jpeg") || lower.EndsWith(".png") || lower.EndsWith(".bmp"))
            {
                return TrySingleImageUrl(url, "custom_mirror", timeoutMs, ref anyApiSucceeded);
            }
            return TryNictCompatibleSource(url.TrimEnd('/'), "custom_mirror", Cfg.source_selection == 1, timeoutMs, ref anyApiSucceeded);
        }

        private string TryNictCompatibleSource(string baseImgUrl, string sourceName, bool useCloudinary, int timeoutMs, ref bool anyApiSucceeded)
        {
            string jsonUrl = baseImgUrl + "/D531106/latest.json";
            string json = FetchText(jsonUrl, timeoutMs);
            string imageID = ParseNictImageId(json);
            if (imageID == null)
            {
                throw new Exception("unparseable latest.json from " + jsonUrl);
            }
            anyApiSucceeded = true;

            string key = sourceName + ":" + imageID + ":" + Cfg.size + ":" + Cfg.zoom;
            string wpPath = GetWallpaperPath();
            if (key == lastImageKey && File.Exists(wpPath))
            {
                Log.Write(string.Format("[{0}] same imageID, skipping: {1}", sourceName, imageID));
                lastWallpaperPath = wpPath;
                return "same_image";
            }

            Log.Write(string.Format("[{0}] latest imageID={1}, downloading {2}x{2} tiles (concurrency={3})...",
                sourceName, imageID, Cfg.size, Cfg.max_concurrency));

            int grid = Cfg.size;
            List<Tuple<int, int>> coords = new List<Tuple<int, int>>(grid * grid);
            for (int x = 0; x < grid; x++)
            {
                for (int y = 0; y < grid; y++)
                {
                    coords.Add(Tuple.Create(x, y));
                }
            }

            bool allOk = true;
            object failLock = new object();
            ParallelOptions opts = new ParallelOptions();
            opts.MaxDegreeOfParallelism = Cfg.max_concurrency;
            Parallel.ForEach(coords, opts, (coord, loopState) =>
            {
                if (!allOk) { loopState.Stop(); return; }
                int x = coord.Item1;
                int y = coord.Item2;
                string originUrl = string.Format("{0}/D531106/{1}d/550/{2}_{3}_{4}.png", baseImgUrl, grid, imageID, x, y);
                string fetchUrl = (useCloudinary && !string.IsNullOrWhiteSpace(Cfg.cloud_name))
                    ? CloudinaryUpload.BuildFetchUrl(Cfg.cloud_name, originUrl)
                    : originUrl;
                string tilePath = Path.Combine(Cfg.image_folder, string.Format("{0}_{1}_{2}.png", sourceName, x, y));

                if (!CloudinaryUpload.DownloadFileWithRetry(fetchUrl, tilePath, timeoutMs, 2))
                {
                    lock (failLock) { allOk = false; }
                    loopState.Stop();
                }
            });

            if (!allOk)
            {
                CleanupTempTiles(sourceName, grid);
                throw new Exception("one or more tiles failed to download");
            }

            StitchTiles(sourceName, grid, true, imageID);
            lastImageKey = key;
            Log.Write(string.Format("[{0}] updated successfully ({1})", sourceName, imageID));
            return "success";
        }

        private string TryHimawariRammb(int timeoutMs, ref bool anyApiSucceeded)
        {
            const string jsonUrl = "https://slider.cira.colostate.edu/data/json/himawari/full_disk/geocolor/latest_times.json";
            string json = FetchText(jsonUrl, timeoutMs);
            Match m = Regex.Match(json, "(\\d{14})");
            if (!m.Success)
            {
                throw new Exception("invalid RAMMB latest_times.json response");
            }
            anyApiSucceeded = true;

            string ts = m.Groups[1].Value;
            string yyyy = ts.Substring(0, 4);
            string mm = ts.Substring(4, 2);
            string dd = ts.Substring(6, 2);

            int zoomLevel;
            int grid;
            if (Cfg.size <= 1) { zoomLevel = 0; grid = 1; }
            else if (Cfg.size == 2) { zoomLevel = 1; grid = 2; }
            else if (Cfg.size == 4) { zoomLevel = 2; grid = 4; }
            else { zoomLevel = 3; grid = 8; }

            string key = "himawari_rammb:" + ts + ":" + zoomLevel + ":" + Cfg.zoom;
            string wpPath = GetWallpaperPath();
            if (key == lastImageKey && File.Exists(wpPath))
            {
                Log.Write(string.Format("[himawari_rammb] same frame, skipping: {0}", ts));
                lastWallpaperPath = wpPath;
                return "same_image";
            }

            Log.Write(string.Format("[himawari_rammb] latest ts={0}, downloading {1}x{1} tiles (zoom 0{2})...", ts, grid, zoomLevel));

            List<Tuple<int, int>> coords = new List<Tuple<int, int>>(grid * grid);
            for (int row = 0; row < grid; row++)
            {
                for (int col = 0; col < grid; col++)
                {
                    coords.Add(Tuple.Create(row, col));
                }
            }

            bool allOk = true;
            object failLock = new object();
            ParallelOptions opts = new ParallelOptions();
            opts.MaxDegreeOfParallelism = Cfg.max_concurrency;
            Parallel.ForEach(coords, opts, (coord, loopState) =>
            {
                if (!allOk) { loopState.Stop(); return; }
                int row = coord.Item1;
                int col = coord.Item2;
                string url = string.Format(
                    "https://slider.cira.colostate.edu/data/imagery/{0}/{1}/{2}/himawari---full_disk/geocolor/{3}/{4:D2}/{5:D3}_{6:D3}.png",
                    yyyy, mm, dd, ts, zoomLevel, row, col);
                string tilePath = Path.Combine(Cfg.image_folder, string.Format("rammb_{0}_{1}.png", row, col));

                if (!CloudinaryUpload.DownloadFileWithRetry(url, tilePath, timeoutMs, 2))
                {
                    lock (failLock) { allOk = false; }
                    loopState.Stop();
                }
            });

            if (!allOk)
            {
                CleanupTempTiles("rammb", grid);
                throw new Exception("one or more RAMMB tiles failed to download");
            }

            string archiveId = string.Format("{0}-{1}-{2}-{3}", yyyy, mm, dd, ts.Substring(8, 6));
            StitchTiles("rammb", grid, false, archiveId);
            lastImageKey = key;
            Log.Write(string.Format("[himawari_rammb] updated successfully ({0})", ts));
            return "success";
        }

        private string TryNoaaGoes(string satName, string sourceName, int timeoutMs, ref bool anyApiSucceeded)
        {
            string res = Cfg.size >= 8 ? "5424x5424.jpg" : "1808x1808.jpg";
            string url = string.Format("https://cdn.star.nesdis.noaa.gov/{0}/ABI/FD/GEOCOLOR/{1}", satName, res);
            return TrySingleImageUrl(url, sourceName, timeoutMs, ref anyApiSucceeded);
        }

        private string TrySingleImageUrl(string url, string sourceName, int timeoutMs, ref bool anyApiSucceeded)
        {
            string tag = FetchRemoteTag(url, timeoutMs);
            anyApiSucceeded = true;

            string key = sourceName + ":" + tag + ":" + Cfg.zoom;
            string wpPath = GetWallpaperPath();
            if (key == lastImageKey && File.Exists(wpPath))
            {
                Log.Write(string.Format("[{0}] same frame, skipping: {1}", sourceName, tag));
                lastWallpaperPath = wpPath;
                return "same_image";
            }

            Log.Write(string.Format("[{0}] downloading {1}...", sourceName, url));
            string rawPath = Path.Combine(Cfg.image_folder, sourceName + "_raw.img");
            if (!CloudinaryUpload.DownloadFileWithRetry(url, rawPath, Math.Max(timeoutMs, 20000), 2))
            {
                throw new Exception("failed to download " + url);
            }

            try
            {
                using (Image raw = Image.FromFile(rawPath))
                using (Bitmap bmp = new Bitmap(raw.Width, raw.Height))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.DrawImage(raw, 0, 0, raw.Width, raw.Height);
                    }
                    SaveWallpaperBitmap(bmp, DateTime.UtcNow.ToString("yyyy-MM-dd-HHmmss"));
                }
            }
            finally
            {
                try { if (File.Exists(rawPath)) File.Delete(rawPath); } catch { }
            }

            lastImageKey = key;
            Log.Write(string.Format("[{0}] updated successfully ({1})", sourceName, tag));
            return "success";
        }

        private static string FetchText(string url, int timeoutMs)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.Timeout = timeoutMs;
            request.ReadWriteTimeout = timeoutMs;
            request.AllowAutoRedirect = true;
            request.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) EarthLiveSharp";

            using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
            {
                if (response.StatusCode != HttpStatusCode.OK)
                {
                    throw new Exception("HTTP " + (int)response.StatusCode + " for " + url);
                }
                using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                {
                    return reader.ReadToEnd();
                }
            }
        }

        private static string FetchRemoteTag(string url, int timeoutMs)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "HEAD";
            request.Timeout = timeoutMs;
            request.ReadWriteTimeout = timeoutMs;
            request.AllowAutoRedirect = true;
            request.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) EarthLiveSharp";

            using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
            {
                if (response.StatusCode != HttpStatusCode.OK)
                {
                    throw new Exception("HTTP " + (int)response.StatusCode + " for " + url);
                }
                string etag = response.Headers["ETag"];
                if (!string.IsNullOrEmpty(etag)) return etag.Trim('"');
                string lastMod = response.Headers["Last-Modified"];
                if (!string.IsNullOrEmpty(lastMod)) return lastMod;
                return DateTime.UtcNow.ToString("yyyyMMddHHmm");
            }
        }

        private static string ParseNictImageId(string json)
        {
            Match m = Regex.Match(json, "\"date\"\\s*:\\s*\"(\\d{4}-\\d{2}-\\d{2} \\d{2}:\\d{2}:\\d{2})\"");
            if (!m.Success) return null;
            return m.Groups[1].Value.Replace("-", "/").Replace(":", "").Replace(" ", "/");
        }

        private void CleanupTempTiles(string prefix, int grid)
        {
            for (int a = 0; a < grid; a++)
            {
                for (int b = 0; b < grid; b++)
                {
                    string path = Path.Combine(Cfg.image_folder, string.Format("{0}_{1}_{2}.png", prefix, a, b));
                    try { if (File.Exists(path)) File.Delete(path); } catch { }
                }
            }
        }

        private void StitchTiles(string prefix, int grid, bool firstIndexIsX, string archiveId)
        {
            string firstTilePath = Path.Combine(Cfg.image_folder, string.Format("{0}_0_0.png", prefix));
            int tileW;
            int tileH;
            using (Image sample = Image.FromFile(firstTilePath))
            {
                tileW = sample.Width;
                tileH = sample.Height;
            }

            using (Bitmap canvas = new Bitmap(tileW * grid, tileH * grid))
            {
                using (Graphics g = Graphics.FromImage(canvas))
                {
                    g.Clear(Color.Black);
                    for (int a = 0; a < grid; a++)
                    {
                        for (int b = 0; b < grid; b++)
                        {
                            string path = Path.Combine(Cfg.image_folder, string.Format("{0}_{1}_{2}.png", prefix, a, b));
                            using (Image tile = Image.FromFile(path))
                            {
                                int drawX = firstIndexIsX ? a * tileW : b * tileW;
                                int drawY = firstIndexIsX ? b * tileH : a * tileH;
                                g.DrawImage(tile, drawX, drawY, tileW, tileH);
                            }
                            try { File.Delete(path); } catch { }
                        }
                    }
                }
                SaveWallpaperBitmap(canvas, archiveId);
            }
        }

        private string GetWallpaperPath()
        {
            return Path.Combine(Cfg.image_folder, "wallpaper." + Cfg.wallpaper_format);
        }

        private ImageFormat GetImageFormat()
        {
            if (Cfg.wallpaper_format == "bmp") return ImageFormat.Bmp;
            if (Cfg.wallpaper_format == "jpg") return ImageFormat.Jpeg;
            return ImageFormat.Png;
        }

        private static void SaveImageWithFormat(Bitmap bmp, string path, ImageFormat fmt)
        {
            if (fmt == ImageFormat.Jpeg)
            {
                ImageCodecInfo jpgEncoder = null;
                ImageCodecInfo[] codecs = ImageCodecInfo.GetImageEncoders();
                for (int i = 0; i < codecs.Length; i++)
                {
                    if (codecs[i].FormatID == ImageFormat.Jpeg.Guid)
                    {
                        jpgEncoder = codecs[i];
                        break;
                    }
                }
                if (jpgEncoder != null)
                {
                    using (EncoderParameters ep = new EncoderParameters(1))
                    {
                        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
                        bmp.Save(path, jpgEncoder, ep);
                        return;
                    }
                }
            }
            bmp.Save(path, fmt);
        }

        private void SaveWallpaperBitmap(Bitmap source, string archiveId)
        {
            string outPath = GetWallpaperPath();
            string tmpPath = outPath + ".tmp";
            ImageFormat fmt = GetImageFormat();

            int newW = (Cfg.zoom >= 1 && Cfg.zoom < 100) ? Math.Max(1, source.Width * Cfg.zoom / 100) : source.Width;
            int newH = (Cfg.zoom >= 1 && Cfg.zoom < 100) ? Math.Max(1, source.Height * Cfg.zoom / 100) : source.Height;

            // Use 24bppRgb (no alpha channel) so Windows transcodes wallpapers reliably
            using (Bitmap output = new Bitmap(newW, newH, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(output))
                {
                    g.Clear(Color.Black);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.DrawImage(source, 0, 0, newW, newH);
                }
                SaveImageWithFormat(output, tmpPath, fmt);
            }

            if (File.Exists(outPath))
            {
                File.Delete(outPath);
            }
            File.Move(tmpPath, outPath);
            lastWallpaperPath = outPath;

            if (Cfg.saveTexture && !string.IsNullOrEmpty(Cfg.saveDirectory) && Cfg.saveDirectory != "selected Directory")
            {
                try
                {
                    if (!Directory.Exists(Cfg.saveDirectory))
                    {
                        Directory.CreateDirectory(Cfg.saveDirectory);
                    }
                    string safeId = string.IsNullOrEmpty(archiveId)
                        ? DateTime.UtcNow.ToString("yyyy-MM-dd-HHmmss")
                        : archiveId.Replace("/", "-");
                    string fileName = string.Format("wallpaper_{0}.{1}", safeId, Cfg.wallpaper_format);
                    File.Copy(outPath, Path.Combine(Cfg.saveDirectory, fileName), true);
                }
                catch (Exception e)
                {
                    Log.Write("[can't save wallpaper to distDirectory] " + e.Message);
                }
            }
        }

        private void InitFolder()
        {
            if (!Directory.Exists(Cfg.image_folder))
            {
                Log.Write("[himawari8 create folder]");
                Directory.CreateDirectory(Cfg.image_folder);
            }
        }

        public void ResetState()
        {
            lastImageKey = "";
        }

        /// <summary>
        /// Clean Cloudinary fetch cache to prevent storage bloat.
        /// Requires api_key and api_secret in App.config.
        /// </summary>
        public void CleanCDN()
        {
            if (Cfg.source_selection != 1) return;
            if (string.IsNullOrEmpty(Cfg.api_key)) return;
            if (string.IsNullOrEmpty(Cfg.api_secret)) return;

            try
            {
                string url = "https://api.cloudinary.com/v1_1/" + Cfg.cloud_name
                           + "/resources/image/fetch?prefix=https://himawari.asia&max_results=500";
                HttpWebRequest request = WebRequest.Create(url) as HttpWebRequest;
                request.Method = "DELETE";
                request.Timeout = 30000;
                request.ReadWriteTimeout = 30000;
                request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);

                string credentials = Convert.ToBase64String(
                    Encoding.ASCII.GetBytes(Cfg.api_key + ":" + Cfg.api_secret));
                request.Headers.Add("Authorization", "Basic " + credentials);

                for (int i = 0; i < 3; i++)
                {
                    using (HttpWebResponse response = request.GetResponse() as HttpWebResponse)
                    {
                        if (response.StatusCode != HttpStatusCode.OK)
                        {
                            Log.Write("[cleanCDN] unexpected status: " + (int)response.StatusCode);
                            return;
                        }
                        using (var reader = new StreamReader(response.GetResponseStream()))
                        {
                            string result = reader.ReadToEnd();
                            if (result.Contains("\"error\""))
                            {
                                Log.Write("[cleanCDN] API error: " + result);
                                return;
                            }
                            if (result.Contains("\"partial\":false"))
                            {
                                Log.Write("[cleanCDN] cache cleanup done");
                                return;
                            }
                            Log.Write("[cleanCDN] more resources to delete, batch " + (i + 1));
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Log.Write("[cleanCDN] error: " + e.Message);
            }
        }
    }

    public static class Autostart
    {
        static string key = "EarthLiveSharp";
        public static bool Set(bool enabled)
        {
            RegistryKey runKey = null;
            try
            {
                string path = Application.ExecutablePath;
                runKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
                if (enabled)
                {
                    runKey.SetValue(key, path);
                }
                else
                {
                    if (runKey.GetValue(key) != null)
                    {
                        runKey.DeleteValue(key);
                    }
                }
                return true;
            }
            catch (Exception e)
            {
                Log.Write("[autostart] " + e.Message);
                return false;
            }
            finally
            {
                if (runKey != null)
                {
                    runKey.Close();
                }
            }
        }
    }
}
