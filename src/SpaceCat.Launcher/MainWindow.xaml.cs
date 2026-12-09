using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace SpaceCat.Launcher;

public partial class MainWindow : Window
{
    private const string ReleasesApi = "https://api.github.com/repos/saveliyb703/SpaceCat/releases/latest";
    private static readonly HttpClient UpdateHttp = CreateUpdateClient();
    private readonly string _settingsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceCat");
    private readonly string _settingsFile;
    private Settings _settings = new();
    private Process? _vmProcess;
    private bool _isCheckingUpdates;

    public MainWindow()
    {
        InitializeComponent();
        _settingsFile = Path.Combine(_settingsDirectory, "settings.json");
        Directory.CreateDirectory(_settingsDirectory);
        LoadSettings();
        Log("SpaceCat launcher ready. Configure QEMU and an Android-x86 ISO.");
        Loaded += async (_, _) => await CheckForUpdatesAsync(showUpToDateMessage: false);
    }

    private static HttpClient CreateUpdateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SpaceCat-Updater/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    private async void CheckUpdatesButton_Click(object sender, RoutedEventArgs e)
        => await CheckForUpdatesAsync(showUpToDateMessage: true);

    private async Task CheckForUpdatesAsync(bool showUpToDateMessage)
    {
        if (_isCheckingUpdates) return;
        _isCheckingUpdates = true;
        CheckUpdatesButton.IsEnabled = false;
        try
        {
            Log("Checking GitHub for SpaceCat updates...");
            using var response = await UpdateHttp.GetAsync(ReleasesApi);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                Log("No published SpaceCat releases yet.");
                if (showUpToDateMessage)
                    MessageBox.Show("Пока нет опубликованных обновлений SpaceCat.", "SpaceCat",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = document.RootElement;
            var tag = root.GetProperty("tag_name").GetString() ?? "";
            var releaseUrl = root.TryGetProperty("html_url", out var urlElement)
                ? urlElement.GetString() ?? "https://github.com/saveliyb703/SpaceCat/releases" 
                : "https://github.com/saveliyb703/SpaceCat/releases";

            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var parsedVersion))
                throw new InvalidDataException("Release tag has an invalid version: " + tag);
            var latestVersion = new Version(parsedVersion.Major, parsedVersion.Minor,
                Math.Max(parsedVersion.Build, 0), Math.Max(parsedVersion.Revision, 0));

            var currentVersion = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0, 0);
            if (latestVersion <= currentVersion)
            {
                Log($"SpaceCat is up to date (v{currentVersion}).");
                if (showUpToDateMessage)
                    MessageBox.Show($"Установлена последняя версия SpaceCat: v{currentVersion}.", "SpaceCat",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string? downloadUrl = null;
            foreach (var asset in root.GetProperty("assets").EnumerateArray())
            {
                if (string.Equals(asset.GetProperty("name").GetString(), "SpaceCat-win-x64.zip",
                    StringComparison.OrdinalIgnoreCase))
                {
                    downloadUrl = asset.GetProperty("browser_download_url").GetString();
                    break;
                }
            }

            if (string.IsNullOrWhiteSpace(downloadUrl) ||
                !Uri.TryCreate(downloadUrl, UriKind.Absolute, out var assetUri) ||
                assetUri.Host != "github.com")
                throw new InvalidDataException("The release does not contain a valid SpaceCat-win-x64.zip asset.");

            Log($"Update found: v{latestVersion} (current v{currentVersion}).");
            var answer = MessageBox.Show(
                $"Доступна SpaceCat v{latestVersion}. Установить обновление сейчас?\n\nТекущая версия: v{currentVersion}",
                "Обновление SpaceCat", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (answer != MessageBoxResult.Yes) return;

            await DownloadAndInstallUpdateAsync(assetUri, releaseUrl);
        }
        catch (Exception ex)
        {
            Log("Update check failed: " + ex.Message);
            if (showUpToDateMessage)
                MessageBox.Show("Не удалось проверить обновления. Проверьте подключение к интернету.\n\n" + ex.Message,
                    "SpaceCat", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _isCheckingUpdates = false;
            if (IsLoaded) CheckUpdatesButton.IsEnabled = true;
        }
    }

    private async Task DownloadAndInstallUpdateAsync(Uri downloadUri, string releaseUrl)
    {
        var updateDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpaceCat", "updates");
        Directory.CreateDirectory(updateDirectory);
        var archivePath = Path.Combine(updateDirectory, "SpaceCat-win-x64.zip");
        var scriptPath = Path.Combine(updateDirectory, "apply-update.ps1");
        var installDirectory = AppContext.BaseDirectory;
        var executablePath = Environment.ProcessPath
            ?? throw new InvalidOperationException("Cannot determine the SpaceCat executable path.");

        if (!await CanWriteToDirectoryAsync(installDirectory))
            throw new UnauthorizedAccessException(
                "Папка SpaceCat недоступна для записи. Переместите программу в папку пользователя, например %LocalAppData%\\Programs\\SpaceCat, и повторите обновление.");

        Log("Downloading update package...");
        using (var response = await UpdateHttp.GetAsync(downloadUri))
        {
            response.EnsureSuccessStatusCode();
            await using var output = File.Create(archivePath);
            await response.Content.CopyToAsync(output);
        }

        const string updaterScript = """
param(
    [int]$ProcessId,
    [string]$ArchivePath,
    [string]$InstallDirectory,
    [string]$ExecutablePath
)
$ErrorActionPreference = 'Stop'
$logPath = Join-Path $env:LOCALAPPDATA 'SpaceCat\\update.log'
try {
    while (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue) {
        Start-Sleep -Milliseconds 500
    }
    $stage = Join-Path $env:TEMP ('SpaceCat-update-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $stage -Force | Out-Null
    Expand-Archive -LiteralPath $ArchivePath -DestinationPath $stage -Force
    Get-ChildItem -LiteralPath $stage -Force | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $InstallDirectory -Recurse -Force
    }
    Remove-Item -LiteralPath $stage -Recurse -Force
    Remove-Item -LiteralPath $ArchivePath -Force
    Start-Process -FilePath $ExecutablePath
    'Update completed.' | Out-File -FilePath $logPath -Append
}
catch {
    $_ | Out-File -FilePath $logPath -Append
    if (Test-Path -LiteralPath $ExecutablePath) {
        Start-Process -FilePath $ExecutablePath
    }
}
""";
        await File.WriteAllTextAsync(scriptPath, updaterScript);

        var updater = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = updateDirectory
        };
        updater.ArgumentList.Add("-NoProfile");
        updater.ArgumentList.Add("-ExecutionPolicy");
        updater.ArgumentList.Add("Bypass");
        updater.ArgumentList.Add("-File");
        updater.ArgumentList.Add(scriptPath);
        updater.ArgumentList.Add("-ProcessId");
        updater.ArgumentList.Add(Environment.ProcessId.ToString());
        updater.ArgumentList.Add("-ArchivePath");
        updater.ArgumentList.Add(archivePath);
        updater.ArgumentList.Add("-InstallDirectory");
        updater.ArgumentList.Add(installDirectory);
        updater.ArgumentList.Add("-ExecutablePath");
        updater.ArgumentList.Add(executablePath);

        using var updaterProcess = Process.Start(updater);
        if (updaterProcess is null)
            throw new InvalidOperationException("Could not start the update helper.");
        Log("Update downloaded. SpaceCat will close, install the update and restart.");
        Application.Current.Shutdown();
    }

    private static async Task<bool> CanWriteToDirectoryAsync(string directory)
    {
        try
        {
            var probe = Path.Combine(directory, ".spacecat-write-test-" + Guid.NewGuid().ToString("N"));
            await File.WriteAllTextAsync(probe, "test");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    private void LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsFile))
                _settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(_settingsFile)) ?? new();
        }
        catch (Exception ex) { Log("Could not load settings: " + ex.Message); }

        IsoPathBox.Text = _settings.IsoPath;
        QemuPathBox.Text = _settings.QemuPath;
        QemuImgPathBox.Text = _settings.QemuImgPath;
        DiskPathBox.Text = string.IsNullOrWhiteSpace(_settings.DiskPath)
            ? Path.Combine(_settingsDirectory, "android-data.qcow2") : _settings.DiskPath;
        SelectCombo(RamBox, _settings.RamGb.ToString());
        SelectCombo(CpuBox, _settings.CpuCores.ToString());
        SelectCombo(AccelBox, _settings.UseWhpx ? "WHPX (Windows Hypervisor Platform)" : "Software emulation (slow)");
    }

    private static void SelectCombo(ComboBox combo, string value)
    {
        foreach (ComboBoxItem item in combo.Items)
            if (string.Equals(item.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase))
                combo.SelectedItem = item;
    }

    private void SaveSettings()
    {
        _settings.IsoPath = IsoPathBox.Text;
        _settings.QemuPath = QemuPathBox.Text;
        _settings.QemuImgPath = QemuImgPathBox.Text;
        _settings.DiskPath = DiskPathBox.Text;
        _settings.RamGb = int.Parse(((ComboBoxItem)RamBox.SelectedItem).Content.ToString()!);
        _settings.CpuCores = int.Parse(((ComboBoxItem)CpuBox.SelectedItem).Content.ToString()!);
        _settings.UseWhpx = AccelBox.SelectedIndex == 0;
        File.WriteAllText(_settingsFile, JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string PickFile(string filter)
    {
        var dialog = new OpenFileDialog { Filter = filter, CheckFileExists = true };
        return dialog.ShowDialog() == true ? dialog.FileName : "";
    }

    private void BrowseIso_Click(object sender, RoutedEventArgs e)
    {
        var path = PickFile("Android ISO (*.iso)|*.iso|All files (*.*)|*.*");
        if (path.Length > 0) { IsoPathBox.Text = path; SaveSettings(); }
    }

    private void BrowseQemu_Click(object sender, RoutedEventArgs e)
    {
        var path = PickFile("QEMU executable (qemu-system-x86_64.exe)|qemu-system-x86_64.exe|Executable (*.exe)|*.exe");
        if (path.Length > 0) { QemuPathBox.Text = path; SaveSettings(); }
    }

    private void BrowseQemuImg_Click(object sender, RoutedEventArgs e)
    {
        var path = PickFile("QEMU image utility (qemu-img.exe)|qemu-img.exe|Executable (*.exe)|*.exe");
        if (path.Length > 0) { QemuImgPathBox.Text = path; SaveSettings(); }
    }

    private async void CreateDisk_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SaveSettings();
            if (!File.Exists(_settings.QemuImgPath)) throw new FileNotFoundException("Select qemu-img.exe first.");
            var disk = _settings.DiskPath;
            if (File.Exists(disk)) throw new InvalidOperationException("The virtual disk already exists. Choose another filename or use the existing disk.");
            Directory.CreateDirectory(Path.GetDirectoryName(disk)!);
            await RunUtilityAsync(_settings.QemuImgPath, new[] { "create", "-f", "qcow2", disk, "32G" });
            Log("Created 32 GB virtual disk: " + disk);
        }
        catch (Exception ex)
        {
            Log("Disk creation failed: " + ex.Message);
            MessageBox.Show(ex.Message, "SpaceCat", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static async Task RunUtilityAsync(string executable, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start QEMU utility.");
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new InvalidOperationException($"QEMU utility exited with code {process.ExitCode}.");
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SaveSettings();
            if (!File.Exists(_settings.QemuPath)) throw new FileNotFoundException("Select qemu-system-x86_64.exe.");
            if (!File.Exists(_settings.IsoPath)) throw new FileNotFoundException("Select a valid Android-x86 ISO.");
            if (!File.Exists(_settings.DiskPath)) throw new FileNotFoundException("Create the virtual disk first.");
            if (_vmProcess is { HasExited: false }) throw new InvalidOperationException("The Android VM is already running.");

            var psi = new ProcessStartInfo(_settings.QemuPath)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(_settings.QemuPath)!
            };

            string[] args =
            {
                "-machine", "q35", "-m", (_settings.RamGb * 1024).ToString(),
                "-smp", _settings.CpuCores.ToString(),
                "-cpu", "max",
                "-drive", $"file={_settings.DiskPath},format=qcow2,if=virtio",
                "-cdrom", _settings.IsoPath,
                "-boot", "order=d,menu=on",
                "-nic", "user,model=virtio-net-pci",
                "-device", "virtio-vga",
                "-display", "sdl"
            };
            psi.ArgumentList.Add("-accel");
            psi.ArgumentList.Add(_settings.UseWhpx ? "whpx" : "tcg");
            foreach (var arg in args) psi.ArgumentList.Add(arg);

            _vmProcess = new Process { StartInfo = psi, EnableRaisingEvents = true };
            _vmProcess.Exited += (_, _) => Dispatcher.Invoke(() =>
            {
                StartButton.IsEnabled = true;
                StopButton.IsEnabled = false;
                Log("Android VM stopped.");
            });
            if (!_vmProcess.Start()) throw new InvalidOperationException("QEMU did not start.");
            StartButton.IsEnabled = false;
            StopButton.IsEnabled = true;
            Log("QEMU started. First Android boot may take a few minutes.");
        }
        catch (Exception ex)
        {
            Log("Start failed: " + ex.Message);
            MessageBox.Show(ex.Message, "SpaceCat", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_vmProcess is { HasExited: false })
            {
                _vmProcess.Kill(entireProcessTree: true);
                _vmProcess.WaitForExit(5000);
            }
        }
        catch (Exception ex) { Log("Stop failed: " + ex.Message); }
    }

    private void Log(string message)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => Log(message)); return; }
        LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        LogBox.ScrollToEnd();
    }

    protected override void OnClosed(EventArgs e)
    {
        try { if (_vmProcess is { HasExited: false }) _vmProcess.Kill(entireProcessTree: true); } catch { }
        base.OnClosed(e);
    }

    private sealed class Settings
    {
        public string IsoPath { get; set; } = "";
        public string QemuPath { get; set; } = "";
        public string QemuImgPath { get; set; } = "";
        public string DiskPath { get; set; } = "";
        public int RamGb { get; set; } = 4;
        public int CpuCores { get; set; } = 2;
        public bool UseWhpx { get; set; } = true;
    }
}
