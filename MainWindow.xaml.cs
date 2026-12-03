using System.Windows;

namespace MemoryCleanerApp;

public partial class MainWindow : Window
{
    private static readonly (MemoryCleanOperation Operation, string Name, string Progress)[] AllOperations =
    [
        (MemoryCleanOperation.WorkingSets, "Trim Working Sets", "Trimming working sets…"),
        (MemoryCleanOperation.StandbyList, "Purge Standby List", "Purging standby list…"),
        (MemoryCleanOperation.FileCache, "Flush File Cache", "Flushing file cache…"),
        (MemoryCleanOperation.ModifiedPages, "Flush Modified Pages", "Flushing modified pages…"),
        (MemoryCleanOperation.CombinePages, "Combine Memory Pages", "Combining memory pages…")
    ];

    private readonly MemoryCleanerService _memory;
    private bool _isCleaning;

    public MainWindow()
    {
        InitializeComponent();
        _memory = ((App)Application.Current).Memory;
        Loaded += async (_, _) => await RefreshMemoryAsync();
    }

    private async void WorkingSets_Click(object sender, RoutedEventArgs e) => await CleanAsync(MemoryCleanOperation.WorkingSets, "Trimming working sets…");
    private async void Standby_Click(object sender, RoutedEventArgs e) => await CleanAsync(MemoryCleanOperation.StandbyList, "Purging standby list…");
    private async void FileCache_Click(object sender, RoutedEventArgs e) => await CleanAsync(MemoryCleanOperation.FileCache, "Flushing file cache…");
    private async void ModifiedPages_Click(object sender, RoutedEventArgs e) => await CleanAsync(MemoryCleanOperation.ModifiedPages, "Flushing modified pages…");
    private async void CombinePages_Click(object sender, RoutedEventArgs e) => await CleanAsync(MemoryCleanOperation.CombinePages, "Combining memory pages…");
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshMemoryAsync();

    private async void RunAll_Click(object sender, RoutedEventArgs e)
    {
        if (_isCleaning) return;
        var answer = MessageBox.Show(
            "Run all five memory actions in sequence? This includes clearing cached pages and flushing memory to storage, which can briefly slow apps, file access, or disk activity.\n\nContinue?",
            "Confirm Run All — Memory Cleaner",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        SetBusy(true);
        ResultText.Text = "";
        var outcomes = new List<string>();
        var succeeded = 0;
        try
        {
            for (var i = 0; i < AllOperations.Length; i++)
            {
                var item = AllOperations[i];
                StatusText.Text = $"{item.Progress} ({i + 1} of {AllOperations.Length})";
                try
                {
                    var result = await Task.Run(() => _memory.Clean(item.Operation));
                    if (result.Success) succeeded++;
                    outcomes.Add($"{item.Name}: {(result.Success ? "OK" : "Failed")} — {result.Detail}");
                }
                catch (Exception ex)
                {
                    outcomes.Add($"{item.Name}: Failed — {ex.Message}");
                }
            }

            StatusText.Text = $"Run All finished: {succeeded} of {AllOperations.Length} actions reported success.";
            ResultText.Text = string.Join("\n", outcomes);
            await RefreshMemoryAsync();
        }
        finally { SetBusy(false); }
    }

    private async Task CleanAsync(MemoryCleanOperation operation, string message)
    {
        if (_isCleaning) return;
        SetBusy(true);
        StatusText.Text = message;
        ResultText.Text = "";
        try
        {
            var result = await Task.Run(() => _memory.Clean(operation));
            StatusText.Text = result.Success
                ? $"Complete — {result.Detail}"
                : $"Could not complete — {result.Detail}";
            ResultText.Text = result.Success
                ? $"Available memory: {result.BeforeAvailableMB:N0} → {result.AfterAvailableMB:N0} MB · Physical used: {result.BeforeUsedMB:N0} → {result.AfterUsedMB:N0} MB"
                : "Windows may have denied access. Confirm the administrator prompt was accepted.";
            await RefreshMemoryAsync();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Operation failed.";
            ResultText.Text = ex.Message;
        }
        finally { SetBusy(false); }
    }

    private async Task RefreshMemoryAsync()
    {
        try
        {
            var info = await Task.Run(_memory.GetMemoryInfo);
            AvailableMemory.Text = $"{info.AvailableMB:N0} MB available of {info.TotalMB:N0} MB";
        }
        catch (Exception ex)
        {
            AvailableMemory.Text = "Memory information unavailable";
            StatusText.Text = ex.Message;
        }
    }

    private void SetBusy(bool busy)
    {
        _isCleaning = busy;
        foreach (var button in new[] { WorkingSetsButton, StandbyButton, FileCacheButton, ModifiedPagesButton, CombinePagesButton, RunAllButton, RefreshButton })
            button.IsEnabled = !busy;
    }
}
