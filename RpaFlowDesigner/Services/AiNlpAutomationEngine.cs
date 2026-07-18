using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>
/// AI 与 NLP 命令执行引擎。文本生成/AI 节点调用 OpenAI 兼容的大模型 HTTP 接口（可配置 Endpoint/ApiKey）；
/// 情感分析、文本提取使用本地启发式算法；OCR 需 tesseract 支持。
/// </summary>
public class AiNlpAutomationEngine
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    public CommandExecutionResult Execute(string commandName, IDictionary<string, string> parameters,
        IDictionary<string, object>? variables = null)
    {
        string S(string k) => parameters.TryGetValue(k, out var v) ? CommandHelpers.Resolve(v ?? "", variables) : "";
        try
        {
            return commandName.Trim() switch
            {
                "AiWorkflowNode" or "TextGeneration" => Generate(S("Prompt"), S("Model"), S("Endpoint"), S("ApiKey"),
                    CommandHelpers.ToDouble(S("Temperature"), 0.7), CommandHelpers.ToInt(S("MaxTokens"), 2048), S("VariableName"), variables),
                "TextExtraction" => Extract(S("Text"), S("VariableName"), variables),
                "SentimentAnalysis" => Sentiment(S("Text"), S("VariableName"), variables),
                "OCR" => Ocr(S("ImagePath")),
                _ => CommandExecutionResult.Fail($"未实现的 AI 命令: {commandName}")
            };
        }
        catch (Exception ex)
        {
            return CommandExecutionResult.Fail($"{commandName} 出错: {ex.Message}");
        }
    }

    private CommandExecutionResult Generate(string prompt, string model, string endpoint, string apiKey,
        double temperature, int maxTokens, string varName, IDictionary<string, object>? variables)
    {
        if (string.IsNullOrWhiteSpace(prompt)) return CommandExecutionResult.Fail("提示词为空");
        endpoint = string.IsNullOrWhiteSpace(endpoint)
            ? (Environment.GetEnvironmentVariable("RPA_LLM_ENDPOINT") ?? "https://api.openai.com/v1")
            : endpoint;
        apiKey = string.IsNullOrWhiteSpace(apiKey)
            ? (Environment.GetEnvironmentVariable("RPA_LLM_APIKEY") ?? "")
            : apiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
            return CommandExecutionResult.Fail("未配置 API Key（可在节点参数 ApiKey 或环境变量 RPA_LLM_APIKEY 中设置）");

        var url = endpoint.TrimEnd('/') + "/chat/completions";
        var body = new JObject
        {
            ["model"] = string.IsNullOrWhiteSpace(model) ? "gpt-4" : model,
            ["messages"] = new JArray(new JObject { ["role"] = "user", ["content"] = prompt }),
            ["temperature"] = temperature,
            ["max_tokens"] = maxTokens
        };
        var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body.ToString(), Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);

        var resp = Http.SendAsync(req).GetAwaiter().GetResult();
        var respText = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        if (!resp.IsSuccessStatusCode)
            return CommandExecutionResult.Fail($"大模型接口返回错误 ({(int)resp.StatusCode}): {respText}");

        try
        {
            var jo = JObject.Parse(respText);
            var content = jo["choices"]?[0]?["message"]?["content"]?.ToString() ?? "";
            CommandHelpers.SetVar(variables, string.IsNullOrWhiteSpace(varName) ? null : varName, content);
            return CommandExecutionResult.Ok("AI 生成完成", content);
        }
        catch (Exception ex)
        {
            return CommandExecutionResult.Fail($"解析大模型返回失败: {ex.Message}");
        }
    }

    private static CommandExecutionResult Extract(string text, string varName, IDictionary<string, object>? variables)
    {
        if (string.IsNullOrWhiteSpace(text)) return CommandExecutionResult.Fail("待提取文本为空");
        var emails = Regex.Matches(text, @"[\w.+-]+@[\w-]+\.[\w.-]+").Select(m => m.Value).Distinct().ToList();
        var urls = Regex.Matches(text, @"https?://[^\s""'<>]+").Select(m => m.Value).Distinct().ToList();
        var phones = Regex.Matches(text, @"(?<!\d)(?:\+?\d{1,3}[\s-]?)?(?:\d{3,4}[\s-]?){2,3}\d{3,4}(?!\d)").Select(m => m.Value).Distinct().ToList();
        var ips = Regex.Matches(text, @"\b\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}\b").Select(m => m.Value).Distinct().ToList();

        var result = new Dictionary<string, object>
        {
            ["Text"] = text,
            ["Emails"] = emails,
            ["Urls"] = urls,
            ["Phones"] = phones,
            ["IPs"] = ips
        };
        var summary = $"邮箱 {emails.Count} / 网址 {urls.Count} / 电话 {phones.Count} / IP {ips.Count}";
        CommandHelpers.SetVar(variables, string.IsNullOrWhiteSpace(varName) ? null : varName, result);
        return CommandExecutionResult.Ok($"文本提取完成：{summary}", summary);
    }

    private static CommandExecutionResult Sentiment(string text, string varName, IDictionary<string, object>? variables)
    {
        if (string.IsNullOrWhiteSpace(text)) return CommandExecutionResult.Fail("待分析文本为空");
        var positive = new[] { "好", "优秀", "满意", "喜欢", "棒", "赞", "成功", "happy", "good", "great", "excellent", "love", "positive", "推荐" };
        var negative = new[] { "差", "糟糕", "失败", "讨厌", "坏", "问题", "错误", "投诉", "bad", "terrible", "hate", "negative", "失望", "差评" };

        int score = 0;
        foreach (var w in positive) if (text.Contains(w, StringComparison.OrdinalIgnoreCase)) score++;
        foreach (var w in negative) if (text.Contains(w, StringComparison.OrdinalIgnoreCase)) score--;

        string label = score > 0 ? "正面" : score < 0 ? "负面" : "中性";
        var result = new Dictionary<string, object> { ["Label"] = label, ["Score"] = score };
        CommandHelpers.SetVar(variables, string.IsNullOrWhiteSpace(varName) ? null : varName, result);
        return CommandExecutionResult.Ok($"情感分析结果：{label}（得分 {score}）", $"{label} ({score})");
    }

    private static CommandExecutionResult Ocr(string imagePath)
        => CommandExecutionResult.Fail(
            "OCR 需要本地安装 Tesseract 并集成其 .NET 封装（如 Tesseract 包）。请安装后在此处调用其 API，或在节点前用「运行程序」直接调用 tesseract 命令行。");
}
