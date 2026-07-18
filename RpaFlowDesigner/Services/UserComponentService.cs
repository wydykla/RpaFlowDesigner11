using System.Collections.ObjectModel;
using System.IO;
using Newtonsoft.Json;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>用户组件持久化服务：在应用数据目录中以单个 JSON 文件保存全部用户自定义组件。</summary>
public class UserComponentService
{
    private static readonly string StorageDir = Path.Combine(
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),
        "RpaFlowDesigner", "UserComponents");

    private static readonly string StorageFile = Path.Combine(StorageDir, "usercomponents.json");

    public ObservableCollection<UserComponent> Components { get; } = new();

    /// <summary>组件集合发生变化（增 / 删 / 改名）时触发，供命令注册表重建「用户组件」分类。</summary>
    public event System.EventHandler? Changed;

    public UserComponentService()
    {
        Load();
    }

    private void Load()
    {
        Components.Clear();
        try
        {
            if (!File.Exists(StorageFile)) return;
            var json = File.ReadAllText(StorageFile);
            if (string.IsNullOrWhiteSpace(json)) return;
            var list = JsonConvert.DeserializeObject<List<UserComponent>>(json);
            if (list == null) return;
            foreach (var c in list)
                Components.Add(c);
        }
        catch
        {
            // 文件损坏不影响启动，组件库保持为空
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(StorageDir);
            var json = JsonConvert.SerializeObject(Components.ToList(), Formatting.Indented);
            File.WriteAllText(StorageFile, json);
        }
        catch
        {
            // 写盘失败静默忽略（不影响内存中的使用）
        }
    }

    public UserComponent? GetById(string id) => Components.FirstOrDefault(c => c.Id == id);

    public void Save(UserComponent component)
    {
        // 同名组件视为更新（替换），避免重复堆积
        var existing = GetById(component.Id);
        if (existing != null)
        {
            var idx = Components.IndexOf(existing);
            Components[idx] = component;
        }
        else
        {
            Components.Add(component);
        }
        Save();
        Changed?.Invoke(this, System.EventArgs.Empty);
    }

    public void Delete(string id)
    {
        var existing = GetById(id);
        if (existing == null) return;
        Components.Remove(existing);
        Save();
        Changed?.Invoke(this, System.EventArgs.Empty);
    }
}
