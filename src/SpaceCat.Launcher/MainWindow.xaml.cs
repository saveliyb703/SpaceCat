using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace SpaceCat.Launcher;

public partial class MainWindow : Window
{
    private readonly string _settingsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceCat");
    private readonly string _settingsFile;
    private Settings _settings = new();
    private Process? _vmProcess;

    public MainWindow()
    {
        InitializeComponent();
        _settingsFile = Path.Combine(_settingsDirectory, "settings.json");
        Directory.CreateDirectory(_settingsDirectory);
        LoadSettings();
        Log("SpaceCat launcher ready. Configure QEMU and an Android-x86 ISO.");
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
