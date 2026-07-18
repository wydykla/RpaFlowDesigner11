using System.Collections.ObjectModel;

namespace RpaFlowDesigner.Services;

/// <summary>撤销/重做服务</summary>
public class UndoRedoService
{
    private readonly Stack<UndoRedoAction> _undoStack = new();
    private readonly Stack<UndoRedoAction> _redoStack = new();
    private const int MaxActions = 100;

    public event EventHandler? StackChanged;

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;

    public string UndoDescription => _undoStack.Count > 0 ? _undoStack.Peek().Description : string.Empty;
    public string RedoDescription => _redoStack.Count > 0 ? _redoStack.Peek().Description : string.Empty;

    public void RecordAction(UndoRedoAction action)
    {
        _undoStack.Push(action);
        _redoStack.Clear();
        if (_undoStack.Count > MaxActions)
        {
            var list = _undoStack.ToList();
            list.RemoveAt(0);
            _undoStack.Clear();
            for (int i = list.Count - 1; i >= 0; i--)
                _undoStack.Push(list[i]);
        }
        StackChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool Undo()
    {
        if (!CanUndo) return false;
        var action = _undoStack.Pop();
        action.Undo();
        _redoStack.Push(action);
        StackChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo) return false;
        var action = _redoStack.Pop();
        action.Redo();
        _undoStack.Push(action);
        StackChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void Clear()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        StackChanged?.Invoke(this, EventArgs.Empty);
    }

    public ModelSnapshot CreateSnapshot<T>(T model) where T : class
    {
        return new ModelSnapshot
        {
            Data = Newtonsoft.Json.JsonConvert.SerializeObject(model, new Newtonsoft.Json.JsonSerializerSettings
            {
                TypeNameHandling = Newtonsoft.Json.TypeNameHandling.Auto,
                Formatting = Newtonsoft.Json.Formatting.None
            }),
            Type = typeof(T)
        };
    }

    public T? RestoreSnapshot<T>(ModelSnapshot snapshot) where T : class
    {
        if (snapshot.Type != typeof(T)) return null;
        return Newtonsoft.Json.JsonConvert.DeserializeObject<T>(snapshot.Data, new Newtonsoft.Json.JsonSerializerSettings
        {
            TypeNameHandling = Newtonsoft.Json.TypeNameHandling.Auto
        });
    }
}

public class ModelSnapshot
{
    public string Data { get; set; } = string.Empty;
    public Type Type { get; set; } = typeof(object);
}
