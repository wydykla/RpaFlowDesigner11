using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>
/// Excel 操作命令执行引擎（零依赖：基于 System.IO.Compression + LINQ to XML 直接读写 .xlsx）。
/// 字符串以 inlineStr 写入（无需维护 sharedStrings 索引），数字以数值单元格写入。
/// 引擎持有跨节点的工作簿会话，支持「打开 → 多次读写 → 保存 → 关闭」。
/// </summary>
public class ExcelAutomationEngine
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Rns = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private readonly Dictionary<string, ExcelWorkbook> _workbooks = new(StringComparer.OrdinalIgnoreCase);

    public CommandExecutionResult Execute(string commandName, IDictionary<string, string> parameters,
        IDictionary<string, object>? variables = null)
    {
        string S(string k) => parameters.TryGetValue(k, out var v) ? CommandHelpers.Resolve(v ?? "", variables) : "";
        try
        {
            return commandName.Trim() switch
            {
                "OpenWorkbook" => Open(S("WorkbookPath")),
                "CloseWorkbook" => Close(S("WorkbookPath")),
                "SaveWorkbook" => Save(S("WorkbookPath")),
                "ReadCell" => ReadCell(S("WorkbookPath"), S("Sheet"), S("Cell"), S("VariableName"), variables),
                "WriteCell" => WriteCell(S("WorkbookPath"), S("Sheet"), S("Cell"), S("Value"), variables),
                "ReadRange" => ReadRange(S("WorkbookPath"), S("Sheet"), S("Range"), S("StartCell"), S("EndCell"), S("VariableName"), variables),
                "WriteRange" => WriteRange(S("WorkbookPath"), S("Sheet"), S("Range"), S("StartCell"), S("Data")),
                _ => CommandExecutionResult.Fail($"未实现的 Excel 命令: {commandName}")
            };
        }
        catch (Exception ex)
        {
            return CommandExecutionResult.Fail($"{commandName} 出错: {ex.Message}");
        }
    }

    private ExcelWorkbook LoadOrGet(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("工作簿路径为空");
        if (_workbooks.TryGetValue(path, out var wb)) return wb;
        wb = new ExcelWorkbook(path);
        _workbooks[path] = wb;
        return wb;
    }

    private CommandExecutionResult Open(string path)
    {
        var wb = LoadOrGet(path);
        return CommandExecutionResult.Ok($"已打开工作簿: {path}（工作表: {string.Join(",", wb.SheetNames)}）",
            string.Join(",", wb.SheetNames));
    }

    private CommandExecutionResult Close(string path)
    {
        if (_workbooks.Remove(path)) return CommandExecutionResult.Ok($"已关闭工作簿: {path}");
        return CommandExecutionResult.Ok($"工作簿未处于打开状态: {path}");
    }

    private CommandExecutionResult Save(string path)
    {
        var wb = LoadOrGet(path);
        wb.Save(path);
        return CommandExecutionResult.Ok($"已保存工作簿: {path}");
    }

    private CommandExecutionResult ReadCell(string path, string sheet, string cell, string varName, IDictionary<string, object>? variables)
    {
        if (string.IsNullOrWhiteSpace(cell)) return CommandExecutionResult.Fail("单元格为空");
        var wb = LoadOrGet(path);
        var value = wb.GetCell(sheet, cell);
        CommandHelpers.SetVar(variables, string.IsNullOrWhiteSpace(varName) ? null : varName, value ?? "");
        return CommandExecutionResult.Ok($"已读取 {sheet}!{cell} = {value}", value);
    }

    private CommandExecutionResult WriteCell(string path, string sheet, string cell, string value, IDictionary<string, object>? variables)
    {
        if (string.IsNullOrWhiteSpace(cell)) return CommandExecutionResult.Fail("单元格为空");
        var wb = LoadOrGet(path);
        wb.SetCell(sheet, cell, value ?? "");
        wb.Save(path);
        return CommandExecutionResult.Ok($"已写入 {sheet}!{cell} = {value}");
    }

    private CommandExecutionResult ReadRange(string path, string sheet, string range, string startCell, string endCell, string varName, IDictionary<string, object>? variables)
    {
        var (c1, r1, c2, r2) = ParseRange(range, startCell, endCell);
        var wb = LoadOrGet(path);
        var table = new List<List<string>>();
        for (int r = r1; r <= r2; r++)
        {
            var row = new List<string>();
            for (int c = c1; c <= c2; c++)
                row.Add(wb.GetCell(sheet, $"{IndexToCol(c)}{r}") ?? "");
            table.Add(row);
        }
        CommandHelpers.SetVar(variables, string.IsNullOrWhiteSpace(varName) ? null : varName, table);
        var text = string.Join("\n", table.Select(row => string.Join("\t", row)));
        return CommandExecutionResult.Ok($"已读取范围 {sheet}!{IndexToCol(c1)}{r1}:{IndexToCol(c2)}{r2}（{table.Count} 行）", text);
    }

    private CommandExecutionResult WriteRange(string path, string sheet, string range, string startCell, string data)
    {
        var (c1, r1, _, _) = ParseRange(range, startCell, null);
        var wb = LoadOrGet(path);
        // 支持二维：行以 \n 分隔，列以 \t 或 , 分隔
        var rows = (data ?? "").Split('\n').Where(l => l.Length > 0).ToList();
        int r = r1;
        foreach (var line in rows)
        {
            var cols = line.Split('\t', ',');
            int c = c1;
            foreach (var col in cols)
            {
                wb.SetCell(sheet, $"{IndexToCol(c)}{r}", col);
                c++;
            }
            r++;
        }
        wb.Save(path);
        return CommandExecutionResult.Ok($"已写入范围 {sheet}! 从 {IndexToCol(c1)}{r1} 起（{rows.Count} 行）");
    }

    private static (int c1, int r1, int c2, int r2) ParseRange(string range, string startCell, string? endCell)
    {
        if (!string.IsNullOrWhiteSpace(range) && range.Contains(':'))
        {
            var parts = range.Split(':');
            var a = ParseRef(parts[0]);
            var b = ParseRef(parts[1]);
            return (a.col, a.row, b.col, b.row);
        }
        var s = ParseRef(startCell);
        if (!string.IsNullOrWhiteSpace(endCell))
        {
            var e = ParseRef(endCell);
            return (s.col, s.row, e.col, e.row);
        }
        return (s.col, s.row, s.col, s.row);
    }

    private static (int col, int row) ParseRef(string reference)
    {
        int i = 0;
        while (i < reference.Length && !char.IsDigit(reference[i])) i++;
        var colStr = reference.Substring(0, i);
        var rowStr = reference.Substring(i);
        return (ColToIndex(colStr), int.TryParse(rowStr, out var r) ? r : 1);
    }

    private static int ColToIndex(string col)
    {
        int n = 0;
        foreach (char c in col.ToUpperInvariant())
            n = n * 26 + (c - 'A' + 1);
        return n;
    }

    private static string IndexToCol(int n)
    {
        string s = "";
        while (n > 0) { n--; s = (char)('A' + n % 26) + s; n /= 26; }
        return s;
    }

    // ============ 工作簿内存模型 ============
    private class ExcelWorkbook
    {
        public List<string> SheetNames { get; } = new();

        // fullName（如 xl/worksheets/sheet1.xml）-> 文档
        private readonly Dictionary<string, XDocument> _sheets = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _sharedStrings = new();
        private readonly string _path;

        public ExcelWorkbook(string path)
        {
            _path = path;
            if (!File.Exists(path)) throw new FileNotFoundException($"Excel 文件不存在: {path}");
            using var zip = ZipFile.OpenRead(path);

            // 共享字符串表
            var ssEntry = zip.GetEntry("xl/sharedStrings.xml");
            if (ssEntry != null)
            {
                var ssDoc = XDocument.Load(ssEntry.Open());
                foreach (var si in ssDoc.Root!.Elements(Ns + "si"))
                    _sharedStrings.Add((string?)si.Value ?? "");
            }

            // workbook.xml -> sheets (name -> r:id) ; rels -> r:id -> target
            var wbEntry = zip.GetEntry("xl/workbook.xml")
                ?? throw new InvalidDataException("缺少 workbook.xml");
            var wbDoc = XDocument.Load(wbEntry.Open());
            var relsEntry = zip.GetEntry("xl/_rels/workbook.xml.rels")
                ?? throw new InvalidDataException("缺少 workbook.xml.rels");
            var relsDoc = XDocument.Load(relsEntry.Open());

            var relMap = relsDoc.Root!.Elements("Relationship")
                .ToDictionary(r => (string)r.Attribute("Id")!, r => (string)r.Attribute("Target")!);

            foreach (var sheet in wbDoc.Root!.Element(Ns + "sheets")!.Elements(Ns + "sheet"))
            {
                var name = (string?)sheet.Attribute("name") ?? "Sheet";
                var rid = (string?)sheet.Attribute(Rns + "id");
                if (rid == null || !relMap.TryGetValue(rid, out var target)) continue;
                var fullName = target.StartsWith("/") ? target.TrimStart('/') : "xl/" + target;
                var sheetEntry = zip.GetEntry(fullName);
                if (sheetEntry == null) continue;
                _sheets[fullName] = XDocument.Load(sheetEntry.Open());
                SheetNames.Add(name);
            }
        }

        private XDocument? GetSheetDoc(string sheetName)
        {
            if (_sheets.Count == 0) return null;
            if (string.IsNullOrWhiteSpace(sheetName)) return _sheets.Values.First();
            // 按 SheetNames 顺序找到对应 fullName（SheetNames 与 _sheets 插入顺序一致）
            int idx = SheetNames.FindIndex(s => s.Equals(sheetName, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) idx = 0;
            return _sheets.Values.ElementAt(idx);
        }

        public string? GetCell(string sheetName, string reference)
        {
            var doc = GetSheetDoc(sheetName);
            if (doc?.Root?.Element(Ns + "sheetData") is not { } sheetData) return null;
            var c = FindCell(sheetData, reference);
            if (c == null) return null;
            var t = (string?)c.Attribute("t");
            var v = c.Element(Ns + "v");
            var isEl = c.Element(Ns + "is");
            if (t == "s" && v != null && int.TryParse((string)v, out var idx) && idx < _sharedStrings.Count)
                return _sharedStrings[idx];
            if (t == "inlineStr" && isEl != null)
                return isEl.Element(Ns + "t")?.Value;
            if (v != null) return (string)v;
            return null;
        }

        public void SetCell(string sheetName, string reference, string value)
        {
            var doc = GetSheetDoc(sheetName)
                ?? throw new InvalidOperationException($"找不到工作表: {sheetName}");
            var sheetData = doc.Root!.Element(Ns + "sheetData")
                ?? doc.Root.Element(Ns + "sheetData");
            if (sheetData == null)
            {
                sheetData = new XElement(Ns + "sheetData");
                doc.Root.Add(sheetData);
            }

            var (col, row) = ParseRef(reference);
            var rowStr = row.ToString();
            var rowEl = sheetData.Elements(Ns + "row")
                .FirstOrDefault(r => (string?)r.Attribute("r") == rowStr);
            if (rowEl == null)
            {
                rowEl = new XElement(Ns + "row", new XAttribute("r", rowStr));
                InsertRowOrdered(sheetData, rowEl, row);
            }

            var c = rowEl.Elements(Ns + "c").FirstOrDefault(x => (string?)x.Attribute("r") == reference);
            if (c == null)
            {
                c = new XElement(Ns + "c", new XAttribute("r", reference));
                InsertCellOrdered(rowEl, c, col);
            }

            if (double.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out _))
            {
                c.Attribute("t")?.Remove();
                c.ReplaceAll(new XElement(Ns + "v", value));
            }
            else
            {
                c.SetAttributeValue("t", "inlineStr");
                c.ReplaceAll(new XElement(Ns + "is",
                    new XElement(Ns + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), value)));
            }
        }

        private static void InsertRowOrdered(XElement sheetData, XElement newRow, int rowNum)
        {
            var rows = sheetData.Elements(Ns + "row").ToList();
            var existing = rows.FirstOrDefault(r => int.Parse((string?)r.Attribute("r") ?? "0") > rowNum);
            if (existing != null) existing.AddBeforeSelf(newRow);
            else sheetData.Add(newRow);
        }

        private static void InsertCellOrdered(XElement rowEl, XElement newCell, int colNum)
        {
            var cells = rowEl.Elements(Ns + "c").ToList();
            var existing = cells.FirstOrDefault(c =>
            {
                var refAttr = (string?)c.Attribute("r") ?? "";
                var (cIdx, _) = ParseRef(refAttr);
                return cIdx > colNum;
            });
            if (existing != null) existing.AddBeforeSelf(newCell);
            else rowEl.Add(newCell);
        }

        private static XElement? FindCell(XElement sheetData, string reference)
        {
            foreach (var row in sheetData.Elements(Ns + "row"))
            {
                var c = row.Elements(Ns + "c").FirstOrDefault(x => (string?)x.Attribute("r") == reference);
                if (c != null) return c;
            }
            return null;
        }

        public void Save(string path)
        {
            var tmp = Path.GetTempFileName();
            using (var outZip = new ZipArchive(File.Create(tmp), ZipArchiveMode.Create, leaveOpen: false))
            using (var inZip = ZipFile.OpenRead(path))
            {
                foreach (var entry in inZip.Entries)
                {
                    var ne = outZip.CreateEntry(entry.FullName);
                    using var os = ne.Open();
                    if (_sheets.TryGetValue(entry.FullName, out var doc))
                        doc.Save(os);
                    else
                    {
                        using var es = entry.Open();
                        es.CopyTo(os);
                    }
                }
            }
            File.Delete(path);
            File.Move(tmp, path);
        }
    }
}
