using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using Eto.Forms;

namespace SkybloxLauncher;

public partial class MainForm
{
    private const string StudioExe = "SkybloxStudioBeta.exe";
    private static readonly string[] StudioYears = { "2013", "2014", "2015", "2016", "2017", "2018", "2019", "2020", "2021", "2022", "2023" };

    private string? studioYear;
    private volatile bool isBusy;
    private string[] availableStudios = Array.Empty<string>();

    private static string StudioFolder(string studio) => Path.Combine(AppDataFolder, "Studio", studio);
    private static string StudioTarget(string studio) => Path.Combine(StudioFolder(studio), StudioExe);

    private async Task RunLauncher()
    {
        if (isBusy) return;
        isBusy = true;
        Application.Instance.AsyncInvoke(() => studioLink.Visible = false);
        try
        {
            await StartLauncher();
            await FindStudios();
        }
        finally
        {
            isRepairMode = false;
            isBusy = false;
            Application.Instance.AsyncInvoke(() =>
            {
                progress.Indeterminate = false;
                studioLink.Visible = availableStudios.Length > 0;
            });
        }
    }

    private async Task FindStudios()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var client = new HttpClient();
        string history = await FetchDeployHistoryAsync(client);
        availableStudios = StudioYears.Where(y => FindVersionLine(history, $"Studio{y}:") != "" || File.Exists(StudioTarget(y))).ToArray();
    }

    private void ShowStudioMenu()
    {
        if (isBusy) return;
        var menu = new ContextMenu();
        foreach (string studio in availableStudios)
        {
            string label = $"Studio {studio}" + (File.Exists(StudioTarget(studio)) ? "" : " (download)");
            menu.Items.Add(new ButtonMenuItem((s, e) =>
            {
                studioYear = studio;
                Task.Run(RunLauncher);
            }) { Text = label });
        }
        menu.Show(studioLink);
    }

    private async Task OpenStudio(string studio)
    {
        if (!OperatingSystem.IsWindows())
        {
            UpdateStatus("Skyblox Studio is only available on Windows.");
            return;
        }

        string target = StudioTarget(studio);
        string localHistoryPath = Path.Combine(AppDataFolder, "DeployHistory.txt");
        string localHistory = File.Exists(localHistoryPath) ? File.ReadAllText(localHistoryPath) : "";

        using var client = new HttpClient();
        string remoteHash = FindVersionLine(await FetchDeployHistoryAsync(client), $"Studio{studio}:");
        bool installed = File.Exists(target);
        bool outdated = remoteHash != "" && remoteHash != FindVersionLine(localHistory, $"Studio{studio}:");

        if (!installed && remoteHash == "")
        {
            UpdateStatus($"Studio {studio} is not available right now.");
            return;
        }

        if (!installed || outdated || isRepairMode)
        {
            if (!IsStudioRunning(studio))
            {
                await InstallStudio(client, studio, installed ? "Updating" : "Downloading");
                if (remoteHash != "") SaveVersionLine(localHistoryPath, remoteHash);
            }
            else if (isRepairMode)
            {
                UpdateStatus($"Close Studio {studio} first, then click 'Repair' again.");
                return;
            }
        }

        SetIndeterminate($"Opening Studio {studio}...");
        Process.Start(new ProcessStartInfo(target) { WorkingDirectory = StudioFolder(studio), UseShellExecute = false });
        await Task.Delay(3000);
        Application.Instance.AsyncInvoke(() => Application.Instance.Quit());
    }

    private async Task InstallStudio(HttpClient client, string studio, string action)
    {
        string name = $"Studio {studio}";
        string folder = StudioFolder(studio);
        string newFolder = folder + ".new";
        string oldFolder = folder + ".old";
        string zip = Path.Combine(AppDataFolder, $"temp_Studio{studio}.zip");

        try
        {
            SetIndeterminate($"{action} {name}...");
            await DownloadFile(client, $"{BaseUrl}/clients/studio/{studio.Substring(2)}studio.zip", zip, name, action);

            SetIndeterminate($"Extracting {name}...");
            DeleteFolder(newFolder);
            DeleteFolder(oldFolder);
            ZipFile.ExtractToDirectory(zip, newFolder);

            string source = newFolder;
            if (!File.Exists(Path.Combine(source, StudioExe)))
                source = Directory.GetDirectories(newFolder).FirstOrDefault(d => File.Exists(Path.Combine(d, StudioExe)))
                    ?? throw new InvalidDataException($"The {name} download is incomplete.");

            if (Directory.Exists(folder)) Directory.Move(folder, oldFolder);
            try
            {
                Directory.Move(source, folder);
            }
            catch
            {
                if (Directory.Exists(oldFolder)) Directory.Move(oldFolder, folder);
                throw;
            }
        }
        finally
        {
            try
            {
                File.Delete(zip);
                DeleteFolder(newFolder);
                if (Directory.Exists(folder)) DeleteFolder(oldFolder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void DeleteFolder(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, true);
    }

    private static bool IsStudioRunning(string studio)
    {
        string target = StudioTarget(studio);
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(StudioExe)))
        {
            using (process)
            {
                try
                {
                    if (string.Equals(process.MainModule?.FileName, target, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
        }
        return false;
    }
}
