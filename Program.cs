using System;
using System.IO;
using System.Web;
using Eto.Forms;

namespace SkybloxLauncher;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        string logPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Skyblox", "launcher_log.txt");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
            File.WriteAllText(logPath, $"Launcher starting at {DateTime.Now}\n");
            File.AppendAllText(logPath, $"Args: {string.Join(" ", args)}\n");

            string? p = null;
            string? t = null;
            string? job = null;
            string? studio = null;
            string y = "2016";

            if (args.Length > 0 && args[0].StartsWith("sclient://", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var uri = new Uri(args[0]);
                    var q = HttpUtility.ParseQueryString(uri.Query);
                    if (uri.Host.Equals("studio", StringComparison.OrdinalIgnoreCase)) studio = q["year"];
                    p = q["place"] ?? q["placeId"];
                    t = q["ticket"];
                    if (Guid.TryParse(q["jobId"], out var jobGuid)) job = jobGuid.ToString();
                    y = (q["2023"] == "true" || q["year"] == "2023") ? "2023" :
                        (q["2022"] == "true" || q["year"] == "2022") ? "2022" :
                        (q["2021"] == "true" || q["year"] == "2021") ? "2021" :
                        (q["2020"] == "true" || q["year"] == "2020") ? "2020" :
                        (q["2019"] == "true" || q["year"] == "2019") ? "2019" :
                        (q["2018"] == "true" || q["year"] == "2018") ? "2018" :
                        (q["2017"] == "true" || q["year"] == "2017") ? "2017" :
                        (q["2016E"] == "true" || string.Equals(q["year"], "2016E", StringComparison.OrdinalIgnoreCase)) ? "2016E" :
                        (q["2015"] == "true" || q["year"] == "2015") ? "2015" :
                        (q["2014"] == "true" || q["year"] == "2014") ? "2014" :
                        (q["2013"] == "true" || q["year"] == "2013") ? "2013" : "2016";
                }
                catch { }
            }

            File.AppendAllText(logPath, "Initializing platform...\n");
#if WINDOWS_PLATFORM
            var platform = new Eto.Wpf.Platform();
#elif MAC_PLATFORM
            var platform = new Eto.Mac.Platform();
#else
            var platform = Eto.Platform.Detect;
#endif
            File.AppendAllText(logPath, $"Platform initialized: {platform.GetType().FullName}\n");

            var app = new Application(platform);
            File.AppendAllText(logPath, "Running application...\n");
            app.Run(new MainForm(p, t, y, job, studio));
            File.AppendAllText(logPath, "Application exited cleanly.\n");
        }
        catch (Exception ex)
        {
            File.AppendAllText(logPath, $"FATAL EXCEPTION: {ex}\n");
        }
    }
}
