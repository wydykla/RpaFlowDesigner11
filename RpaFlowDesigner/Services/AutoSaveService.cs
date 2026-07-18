using System.Timers;
using Timer = System.Timers.Timer;

namespace RpaFlowDesigner.Services;

/// <summary>自动保存服务</summary>
public class AutoSaveService : IDisposable
{
    private readonly Timer _timer;
    private readonly ImportExportService _exportService;
    private readonly string _autoSavePath;
    private bool _isDirty;
    private WorkflowProject? _currentProject;

    public event EventHandler? AutoSaved;
    public event EventHandler<string>? AutoSaveError;

    public bool IsDirty
    {
        get => _isDirty;
        set
        {
            _isDirty = value;
            if (value) LastModifiedTime = DateTime.Now;
        }
    }
    public DateTime LastSaveTime { get; private set; }
    public DateTime LastModifiedTime { get; private set; }
    public bool IsAutoSaveEnabled { get; set; } = true;

    public AutoSaveService(ImportExportService exportService)
    {
        _exportService = exportService;
        _autoSavePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RpaFlowDesigner", "AutoSave");

        Directory.CreateDirectory(_autoSavePath);

        _timer = new Timer(30000); // 30秒
        _timer.Elapsed += OnTimerElapsed;
        _timer.AutoReset = true;
        _timer.Start();
    }

    public void SetProject(WorkflowProject project)
    {
        _currentProject = project;
    }

    public void MarkDirty()
    {
        IsDirty = true;
    }

    private async void OnTimerElapsed(object? sender, ElapsedEventArgs e)
    {
        if (!IsAutoSaveEnabled || !IsDirty || _currentProject == null) return;

        try
        {
            var fileName = $"autosave_{_currentProject.Id}_{DateTime.Now:yyyyMMddHHmmss}.json";
            var filePath = Path.Combine(_autoSavePath, fileName);
            await _exportService.SaveToFileAsync(_currentProject, filePath);

            // 清理旧自动保存文件（保留最近10个）
            CleanupOldFiles();

            LastSaveTime = DateTime.Now;
            IsDirty = false;
            AutoSaved?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            AutoSaveError?.Invoke(this, ex.Message);
        }
    }

    public string? GetLatestAutoSaveFile(string projectId)
    {
        var files = Directory.GetFiles(_autoSavePath, $"autosave_{projectId}_*.json")
            .OrderByDescending(f => f)
            .ToArray();
        return files.FirstOrDefault();
    }

    public void SaveSnapshot(string projectId)
    {
        if (_currentProject == null) return;
        var filePath = Path.Combine(_autoSavePath, $"snapshot_{projectId}_{DateTime.Now:yyyyMMddHHmmss}.json");
        _exportService.SaveToFileAsync(_currentProject, filePath).Wait();
    }

    private void CleanupOldFiles()
    {
        var files = Directory.GetFiles(_autoSavePath, "autosave_*.json")
            .OrderByDescending(f => f)
            .Skip(10)
            .ToArray();
        foreach (var file in files)
        {
            try { File.Delete(file); } catch { }
        }
    }

    public void Dispose()
    {
        _timer?.Stop();
        _timer?.Dispose();
    }
}
