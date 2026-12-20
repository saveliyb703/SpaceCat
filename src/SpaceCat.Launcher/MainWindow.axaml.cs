using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpaceCat.Launcher;

public partial class MainWindow : Window
{
    private const string ReleasesApi = "https://api.github.com/repos/saveliyb703/SpaceCat/releases/latest";
    private const string ReleasesPage = "https://github.com/saveliyb703/SpaceCat/releases";
    private static readonly HttpClient UpdateHttp = CreateUpdateClient();
    private readonly string _settingsDirectory = GetSettingsDirectory();
    private readonly string _settingsFile;
    private Settings _settings = new();
    private Process? _vmProcess;
    private bool _isCheckingUpdates;
    private readonly bool _hardwareAccelerationAvailable;
    private readonly string _hardwareAccelerationName;

    public MainWindow()
    {
        InitializeComponent();
        _settingsFile = Path.Combine(_settingsDirectory, "settings.json");
        Directory.CreateDirectory(_settingsDirectory);

        var acceleration = GetHardwareAcceleration();
        _hardwareAccelerationAvailable = acceleration.Available;
        _hardwareAccelerationName = acceleration.Name;
        PlatformBadge.Text = OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsWindows() ? "WINDOWS" : "LINUX";
        AccelBox.Items.Clear();
        if (_hardwareAccelerationAvailable)
            AccelBox.Items.Add(new ComboBoxItem { Content = _hardwareAccelerationName });
        AccelBox.Items.Add(new ComboBoxItem { Content = OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            ? "Software emulation (x86 Android on Apple Silicon)" : "Software emulation (slow)" });
        AccelBox.SelectedIndex = 0;

        LoadSettings();
        Log("SpaceCat launcher ready. Configure QEMU and an Android-x86 ISO.");
        if (OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
            Log("Apple Silicon detected: x86 Android runs using software emulation (TCG); it will be slower than native virtualization.");
        Opened += async (_, _) => await CheckForUpdatesAsync(showUpToDateMessage: false);
    }

    private static HttpClient CreateUpdateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SpaceCat-Updater/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    private static string GetSettingsDirectory()
    {
        if (OperatingSystem.IsMacOS())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support", "SpaceCat");
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceCat");
        var configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        return Path.Combine(string.IsNullOrWhiteSpace(configHome)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config")
            : configHome, "SpaceCat");
    }

    private static (bool Available, string Name) GetHardwareAcceleration()
    {
        if (OperatingSystem.IsWindows()) return (true, "WHPX (Windows Hypervisor Platform)");
        if (OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.X64)
            return (true, "HVF (Intel Mac)");
        if (OperatingSystem.IsLinux()) return (true, "KVM (Linux)");
        return (false, "");
    }

    private async void CheckUpdatesButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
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
                    await ShowInfoAsync("SpaceCat", "Пока нет опубликованных обновлений SpaceCat.");
                return;
            }

            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = document.RootElement;
            var tag = root.GetProperty("tag_name").GetString() ?? "";
            var releaseUrl = root.TryGetProperty("html_url", out var urlElement)
                ? urlElement.GetString() ?? ReleasesPage : ReleasesPage;

            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var parsedVersion))
                throw new InvalidDataException("Release tag has an invalid version: " + tag);
            var latestVersion = new Version(parsedVersion.Major, parsedVersion.Minor,
                Math.Max(parsedVersion.Build, 0), Math.Max(parsedVersion.Revision, 0));
            var currentVersion = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0, 0);
            if (latestVersion <= currentVersion)
            {
                Log($"SpaceCat is up to date (v{currentVersion}).");
                if (showUpToDateMessage)
                    await ShowInfoAsync("SpaceCat", $"Установлена последняя версия SpaceCat: v{currentVersion}.");
                return;
            }

            var assetName = GetReleaseAssetName();
            var hasAsset = root.GetProperty("assets").EnumerateArray()
                .Any(asset => string.Equals(asset.GetProperty("name").GetString(), assetName, StringComparison.OrdinalIgnoreCase));
            if (!hasAsset)
                throw new InvalidDataException($"The release does not contain the {assetName} asset.");

            Log($"Update found: v{latestVersion} (current v{currentVersion}).");
            if (OperatingSystem.IsMacOS())
            {
                var confirmed = await ShowConfirmAsync("Обновление SpaceCat",
                    $"Доступна SpaceCat v{latestVersion}. Открыть страницу релиза для загрузки обновления?\n\nДля установки перетащите новую SpaceCat.app в папку Applications и подтвердите замену.");
                if (confirmed) OpenUrl(releaseUrl);
                return;
            }

            var answer = await ShowConfirmAsync("Обновление SpaceCat",
                $"Доступна SpaceCat v{latestVersion}. Установить обновление сейчас?\n\nТекущая версия: v{currentVersion}");
            if (answer)
            {
                var asset = root.GetProperty("assets").EnumerateArray()
                    .First(item => string.Equals(item.GetProperty("name").GetString(), assetName, StringComparison.OrdinalIgnoreCase));
                var downloadUrl = asset.GetProperty("browser_download_url").GetString();
                if (string.IsNullOrWhiteSpace(downloadUrl) || !Uri.TryCreate(downloadUrl, UriKind.Absolute, out var assetUri) || assetUri.Host != "github.com")
                    throw new InvalidDataException("The release has an invalid download URL.");
                await DownloadAndInstallWindowsUpdateAsync(assetUri);
            }
        }
        catch (Exception ex)
        {
            Log("Update check failed: " + ex.Message);
            if (showUpToDateMessage)
                await ShowInfoAsync("SpaceCat", "Не удалось проверить обновления. Проверьте подключение к интернету.\n\n" + ex.Message);
        }
        finally
        {
            _isCheckingUpdates = false;
            if (IsVisible) CheckUpdatesButton.IsEnabled = true;
        }
    }

    private static string GetReleaseAssetName()
    {
        if (OperatingSystem.IsMacOS())
            return RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "SpaceCat-macos-arm64.zip" : "SpaceCat-macos-x64.zip";
        return "SpaceCat-win-x64.zip";
    }

    private async Task DownloadAndInstallWindowsUpdateAsync(Uri downloadUri)
    {
        var updateDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpaceCat", "updates");
        Directory.CreateDirectory(updateDirectory);
        var archivePath = Path.Combine(updateDirectory, "SpaceCat-win-x64.zip");
        var scriptPath = Path.Combine(updateDirectory, "apply-update.ps1");
        var installDirectory = AppContext.BaseDirectory;
        var executablePath = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot determine the SpaceCat executable path.");
        if (!await CanWriteToDirectoryAsync(installDirectory))
            throw new UnauthorizedAccessException("Папка SpaceCat недоступна для записи. Переместите программу в доступную для записи папку пользователя и повторите обновление.");

        Log("Downloading update package...");
        using (var response = await UpdateHttp.GetAsync(downloadUri))
        {
            response.EnsureSuccessStatusCode();
            await using var output = File.Create(archivePath);
            await response.Content.CopyToAsync(output);
        }

        const string updaterScript = """
param([int]$ProcessId,[string]$ArchivePath,[string]$InstallDirectory,[string]$ExecutablePath)
$ErrorActionPreference = 'Stop'
$logPath = Join-Path $env:LOCALAPPDATA 'SpaceCat\update.log'
try {
    while (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue) { Start-Sleep -Milliseconds 500 }
    $stage = Join-Path $env:TEMP ('SpaceCat-update-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $stage -Force | Out-Null
    Expand-Archive -LiteralPath $ArchivePath -DestinationPath $stage -Force
    Get-ChildItem -LiteralPath $stage -Force | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $InstallDirectory -Recurse -Force }
    Remove-Item -LiteralPath $stage -Recurse -Force
    Remove-Item -LiteralPath $ArchivePath -Force
    Start-Process -FilePath $ExecutablePath
    'Update completed.' | Out-File -FilePath $logPath -Append
} catch {
    $_ | Out-File -FilePath $logPath -Append
    if (Test-Path -LiteralPath $ExecutablePath) { Start-Process -FilePath $ExecutablePath }
}
""";
        await File.WriteAllTextAsync(scriptPath, updaterScript);
        var updater = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = updateDirectory };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", scriptPath,
                     "-ProcessId", Environment.ProcessId.ToString(), "-ArchivePath", archivePath,
                     "-InstallDirectory", installDirectory, "-ExecutablePath", executablePath })
            updater.ArgumentList.Add(arg);
        _ = Process.Start(updater) ?? throw new InvalidOperationException("Could not start the update helper.");
        Log("Update downloaded. SpaceCat will close, install the update and restart.");
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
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

    private Task ShowInfoAsync(string title, string message) => ShowDialogAsync(title, message, confirm: false);

    private Task<bool> ShowConfirmAsync(string title, string message) => ShowDialogAsync(title, message, confirm: true);

    private async Task<bool> ShowDialogAsync(string title, string message, bool confirm)
    {
        var result = false;
        var dialog = new Window
        {
            Title = title,
            Width = 440,
            SizeToContent = SizeToContent.Height,
            MinHeight = 150,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#171923"))
        };
        var text = new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(20, 20, 20, 16) };
        var buttons = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(12, 0, 20, 16) };
        var primary = new Button { Content = confirm ? "Да" : "OK", MinWidth = 80, IsDefault = true };
        primary.Click += (_, _) => { result = true; dialog.Close(); };
        buttons.Children.Add(primary);
        if (confirm)
        {
            var cancel = new Button { Content = "Нет", MinWidth = 80, IsCancel = true };
            cancel.Click += (_, _) => dialog.Close();
            buttons.Children.Insert(0, cancel);
        }
        dialog.Content = new StackPanel { Children = { text, buttons } };
        await dialog.ShowDialog(this);
        return result;
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { throw new InvalidOperationException("Could not open the release page: " + ex.Message, ex); }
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
        QemuPathBox.Text = string.IsNullOrWhiteSpace(_settings.QemuPath) ? FindQemu("qemu-system-x86_64") : _settings.QemuPath;
        QemuImgPathBox.Text = string.IsNullOrWhiteSpace(_settings.QemuImgPath) ? FindQemu("qemu-img") : _settings.QemuImgPath;
        DiskPathBox.Text = string.IsNullOrWhiteSpace(_settings.DiskPath)
            ? Path.Combine(_settingsDirectory, "android-data.qcow2") : _settings.DiskPath;
        SelectCombo(RamBox, _settings.RamGb.ToString());
        SelectCombo(CpuBox, _settings.CpuCores.ToString());
        AccelBox.SelectedIndex = _hardwareAccelerationAvailable && _settings.UseHardwareAcceleration ? 0 : _hardwareAccelerationAvailable ? 1 : 0;
        SaveSettings();
    }

    private static string FindQemu(string name)
    {
        var executableName = OperatingSystem.IsWindows() ? name + ".exe" : name;
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(folder, executableName);
            if (File.Exists(candidate)) return candidate;
        }
        if (OperatingSystem.IsMacOS())
        {
            foreach (var folder in new[] { "/opt/homebrew/bin", "/usr/local/bin" })
            {
                var candidate = Path.Combine(folder, executableName);
                if (File.Exists(candidate)) return candidate;
            }
        }
        return "";
    }

    private static void SelectCombo(ComboBox combo, string value)
    {
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            var itemValue = item.Content?.ToString()?.Split(' ', 2)[0];
            if (string.Equals(itemValue, value, StringComparison.OrdinalIgnoreCase))
                combo.SelectedItem = item;
        }
    }

    private void SaveSettings()
    {
        if (RamBox.SelectedItem is ComboBoxItem ram && int.TryParse(ram.Content?.ToString()?.Split(' ', 2)[0], out var ramGb))
            _settings.RamGb = ramGb;
        if (CpuBox.SelectedItem is ComboBoxItem cpu && int.TryParse(cpu.Content?.ToString()?.Split(' ', 2)[0], out var cpuCores))
            _settings.CpuCores = cpuCores;
        _settings.IsoPath = IsoPathBox.Text ?? "";
        _settings.QemuPath = QemuPathBox.Text ?? "";
        _settings.QemuImgPath = QemuImgPathBox.Text ?? "";
        _settings.DiskPath = DiskPathBox.Text ?? "";
        _settings.UseHardwareAcceleration = _hardwareAccelerationAvailable && AccelBox.SelectedIndex == 0;
        File.WriteAllText(_settingsFile, JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true }));
    }

    private async Task<string?> PickFileAsync(string title, string description, string pattern)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType(description) { Patterns = new[] { pattern } }, FilePickerFileTypes.All }
        });
        return files.Count == 0 ? null : files[0].Path.LocalPath;
    }

    private async void BrowseIso_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var path = await PickFileAsync("Select Android-x86 ISO", "Android ISO", "*.iso");
        if (path is not null) { IsoPathBox.Text = path; SaveSettings(); }
    }

    private async void BrowseQemu_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var path = await PickFileAsync("Select QEMU system executable", "QEMU", OperatingSystem.IsWindows() ? "qemu-system-x86_64.exe" : "qemu-system-x86_64");
        if (path is not null) { QemuPathBox.Text = path; SaveSettings(); }
    }

    private async void BrowseQemuImg_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var path = await PickFileAsync("Select qemu-img", "QEMU image utility", OperatingSystem.IsWindows() ? "qemu-img.exe" : "qemu-img");
        if (path is not null) { QemuImgPathBox.Text = path; SaveSettings(); }
    }

    private async void CreateDisk_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            SaveSettings();
            if (string.IsNullOrWhiteSpace(_settings.QemuImgPath) || !File.Exists(_settings.QemuImgPath))
                throw new FileNotFoundException("Select qemu-img first. On macOS install QEMU with: brew install qemu");
            var disk = _settings.DiskPath;
            if (string.IsNullOrWhiteSpace(disk)) throw new InvalidOperationException("Enter a path for the virtual disk.");
            if (File.Exists(disk)) throw new InvalidOperationException("The virtual disk already exists. Choose another filename or use the existing disk.");
            var directory = Path.GetDirectoryName(disk);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            await RunUtilityAsync(_settings.QemuImgPath, new[] { "create", "-f", "qcow2", disk, "32G" });
            Log("Created 32 GB virtual disk: " + disk);
        }
        catch (Exception ex)
        {
            Log("Disk creation failed: " + ex.Message);
            await ShowInfoAsync("SpaceCat", ex.Message);
        }
    }

    private static async Task RunUtilityAsync(string executable, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start QEMU utility.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"QEMU utility exited with code {process.ExitCode}.\n{await stderr}\n{await stdout}".Trim());
    }

    private async void Start_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            SaveSettings();
            if (string.IsNullOrWhiteSpace(_settings.QemuPath) || !File.Exists(_settings.QemuPath))
                throw new FileNotFoundException("Select a valid QEMU qemu-system-x86_64 executable.");
            if (!File.Exists(_settings.IsoPath)) throw new FileNotFoundException("Select a valid Android-x86 ISO.");
            if (!File.Exists(_settings.DiskPath)) throw new FileNotFoundException("Create the virtual disk first.");
            if (_vmProcess is { HasExited: false }) throw new InvalidOperationException("The Android VM is already running.");

            var executableDirectory = Path.GetDirectoryName(_settings.QemuPath);
            var psi = new ProcessStartInfo(_settings.QemuPath)
            {
                UseShellExecute = false,
                WorkingDirectory = string.IsNullOrEmpty(executableDirectory) ? Environment.CurrentDirectory : executableDirectory
            };
            var display = OperatingSystem.IsMacOS() ? "cocoa" : "sdl";
            var arguments = new[]
            {
                "-machine", "q35", "-m", (_settings.RamGb * 1024).ToString(),
                "-smp", _settings.CpuCores.ToString(), "-cpu", "max",
                "-drive", $"file={_settings.DiskPath},format=qcow2,if=virtio",
                "-cdrom", _settings.IsoPath, "-boot", "order=d,menu=on",
                "-nic", "user,model=virtio-net-pci", "-device", "virtio-vga", "-display", display
            };
            psi.ArgumentList.Add("-accel");
            psi.ArgumentList.Add(_settings.UseHardwareAcceleration && _hardwareAccelerationAvailable
                ? OperatingSystem.IsWindows() ? "whpx" : OperatingSystem.IsMacOS() ? "hvf" : "kvm"
                : "tcg");
            foreach (var arg in arguments) psi.ArgumentList.Add(arg);

            _vmProcess = new Process { StartInfo = psi, EnableRaisingEvents = true };
            _vmProcess.Exited += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                StartButton.IsEnabled = true;
                StopButton.IsEnabled = false;
                Log("Android VM stopped.");
            });
            if (!_vmProcess.Start()) throw new InvalidOperationException("QEMU did not start.");
            StartButton.IsEnabled = false;
            StopButton.IsEnabled = true;
            Log($"QEMU started using {display} display. First Android boot may take a few minutes.");
        }
        catch (Exception ex)
        {
            Log("Start failed: " + ex.Message);
            await ShowInfoAsync("SpaceCat", ex.Message);
        }
    }

    private async void Stop_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            if (_vmProcess is { HasExited: false })
            {
                _vmProcess.Kill(entireProcessTree: true);
                await _vmProcess.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
        catch (Exception ex) { Log("Stop failed: " + ex.Message); }
    }

    private void Log(string message)
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => Log(message)); return; }
        LogBox.Text = (LogBox.Text ?? "") + $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}";
        LogBox.CaretIndex = LogBox.Text.Length;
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
        [JsonPropertyName("UseWhpx")]
        public bool UseHardwareAcceleration { get; set; } = true;
    }
}
