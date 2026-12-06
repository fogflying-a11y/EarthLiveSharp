using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Windows.Forms;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;

namespace EarthLiveSharp
{
    [ComImport]
    [Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
    }

    [ComImport]
    [Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")]
    internal class DesktopWallpaperClass { }

    static class Wallpaper
    {
        public const int COLOR_DESKTOP = 1;
        public const int SPIF_UPDATEINIFILE = 0x01;
        public const int SPIF_SENDWININICHANGE = 0x02;
        private static int SPI_SETDESKWALLPAPER = 20;

        public static void Set(string fpath)
        {
            if (string.IsNullOrEmpty(fpath) || !File.Exists(fpath))
            {
                return;
            }

            string targetPath = fpath;
            string sfiletype = Path.GetExtension(fpath).TrimStart('.').ToLowerInvariant();
            if (sfiletype != "bmp" && sfiletype != "png" && sfiletype != "jpg" && sfiletype != "jpeg")
            {
                targetPath = Application.StartupPath + @"\wallpaper.bmp";
                using (Image img = Image.FromFile(fpath))
                {
                    img.Save(targetPath, ImageFormat.Bmp);
                }
            }

            // Prefer Windows 8/10/11 IDesktopWallpaper COM API (avoids SystemParametersInfo ERROR_TIMEOUT on multi-monitor setups)
            try
            {
                Log.Write("[wallpaper] setting via IDesktopWallpaper: " + targetPath);
                IDesktopWallpaper dw = (IDesktopWallpaper)(new DesktopWallpaperClass());
                dw.SetWallpaper(null, targetPath);
                return;
            }
            catch (Exception ex)
            {
                Log.Write("[wallpaper] IDesktopWallpaper failed, falling back to SystemParametersInfo: " + ex.Message);
            }

            SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, targetPath, SPIF_UPDATEINIFILE | SPIF_SENDWININICHANGE);
        }

        public static void  SetDefaultStyle()
        {
            int[] elements = { COLOR_DESKTOP };
            int[] colors = { System.Drawing.ColorTranslator.ToWin32(Color.Black) };
            SetSysColors(1, elements, colors);
            RegistryKey runKey = null;
            try
            {
                runKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\desktop", true);
                runKey.SetValue("TileWallpaper", "0");//0 居中 1  平铺 默认
                runKey.SetValue("WallpaperStyle", "0");//2 拉伸
            }
            finally
            {
                runKey.Close();
            }
            return;
        }

        [DllImport("user32.dll")]
        private static extern bool SetSysColors(int cElements, int[] lpaElements, int[] lpaRgbValues);
        /// <summary>
        /// 调用电脑底层的接口
        /// </summary>
        /// <param name="uAction"></param>
        /// <param name="uParam"></param>
        /// <param name="lpvParam">图片的路径</param>
        /// <param name="fuWinIni"></param>
        /// <returns></returns>
        /// uAction Long，指定要设置的参数。参考uAction常数表 
        ///uParam Long，参考uAction常数表 
        ///
        ///lpvParam Any，按引用调用的Integer、Long和数据结构。 
        ///
        ///fuWinIni 这个参数规定了在设置系统参数的时候，是否应更新用户设置参数 
        ///
        ///下面是部分uAction参数，和使用它们的方法： 
        ///
        ///参数    意义和使用方法   
        ///
        ///6    设置视窗的大小，SystemParametersInfo(6, 放大缩小值, P, 0)，lpvParam为long型 
        ///
        ///17    开关屏保程序，SystemParametersInfo(17, False, P, 1)，uParam为布尔型 
        ///
        ///13，24    改变桌面图标水平和垂直间距，uParam为间距值(像素)，lpvParam为long型 
        ///
        ///15    设置屏保等待时间，SystemParametersInfo(15, 秒数, P, 1)，lpvParam为long型 
        ///
        ///20    设置桌面背景墙纸，SystemParametersInfo(20, True, 图片路径, 1) 
        ///
        ///93    开关鼠标轨迹，SystemParametersInfo(93, 数值, P, 1)，uParam为False则关闭 
        ///
        ///97    开关Ctrl+Alt+Del窗口，SystemParametersInfo(97, False, A, 0)，uParam为布尔型 
        [DllImport("user32.dll", EntryPoint = "SystemParametersInfo")]
        private static extern int SystemParametersInfo(int uAction, int uParam, string lpvParam, int fuWinIni);

    }
}
