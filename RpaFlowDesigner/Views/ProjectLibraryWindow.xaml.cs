using System;
using System.IO;
using System.Linq;
using System.Windows;
using Newtonsoft.Json.Linq;

namespace RpaFlowDesigner.Views;

/// <summary>项目库列表项（仅用于展示）。</summary>
public class ProjectListItem
{
    public string FilePath { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime ModifiedAt { get; set; }
    public string ModifiedText => ModifiedAt.ToString("yyyy-MM-dd HH:mm");
}

/// <summary>应用内部项目库窗口：列出 %LocalAppData%/RpaFlowDesigner/Projects 下已保存的流程。</summary>
public partial class ProjectLibraryWindow : Window
{
    private readonly string _directory;
    public string? SelectedFilePath { get; private set; }
    public bool CreateNewRequested { get; private set; }

    public ProjectLibraryWindow(string directory)
    {
        InitializeComponent();
        _directory = directory;
        LoadProjects();
    }

    private void LoadProjects()
    {
        ProjectList.Items.Clear();
        if (!Directory.Exists(_directory)) return;

        foreach (var f in Directory.GetFiles(_directory, "*.rpaflow")
                     .OrderByDescending(File.GetLastWriteTime))
        {
            var name = Path.GetFileNameWithoutExtension(f);
            try
            {
                var txt = File.ReadAllText(f);
                var jo = JObject.Parse(txt);
                if (jo["name"] != null) name = jo["name"]!.ToString();
            }
            catch { /* 解析失败则用文件名 */ }

            ProjectList.Items.Add(new ProjectListItem
            {
                FilePath = f,
                Name = name,
                ModifiedAt = File.GetLastWriteTime(f)
            });
        }
    }

    private ProjectListItem? Selected => ProjectList.SelectedItem as ProjectListItem;

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (Selected == null) return;
        SelectedFilePath = Selected.FilePath;
        DialogResult = true;
    }

    private void ProjectList_MouseDoubleClick(object sender, RoutedEventArgs e)
    {
        if (Selected != null)
        {
            SelectedFilePath = Selected.FilePath;
            DialogResult = true;
        }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Selected == null) return;
        if (MessageBox.Show($"确定删除流程「{Selected.Name}」？此操作不可恢复。",
                "删除确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
        {
            try { File.Delete(Selected.FilePath); } catch { }
            LoadProjects();
        }
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        CreateNewRequested = true;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
