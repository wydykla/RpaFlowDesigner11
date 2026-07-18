using System.Net;
using System.Net.Mail;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>
/// 邮件操作命令执行引擎。发送邮件基于内置 System.Net.Mail（SmtpClient），无需额外依赖。
/// 读取/搜索/下载附件依赖 IMAP（需安装 MailKit 等库），当前给出明确提示。
/// </summary>
public class EmailAutomationEngine
{
    public CommandExecutionResult Execute(string commandName, IDictionary<string, string> parameters,
        IDictionary<string, object>? variables = null)
    {
        string S(string k) => parameters.TryGetValue(k, out var v) ? CommandHelpers.Resolve(v ?? "", variables) : "";
        try
        {
            return commandName.Trim() switch
            {
                "SendEmail" => Send(S("To"), S("Subject"), S("Body"), S("SmtpServer"), CommandHelpers.ToInt(S("Port"), 465),
                    S("Username"), S("Password")),
                "ReadEmail" => NotSupported("读取邮件需 IMAP 支持，请安装 MailKit 并在引擎中集成 ImapClient"),
                "SearchEmail" => NotSupported("搜索邮件需 IMAP 支持，请安装 MailKit 并在引擎中集成 ImapClient"),
                "DownloadAttachment" => NotSupported("下载附件需 IMAP 支持，请安装 MailKit 并在引擎中集成 ImapClient"),
                _ => CommandExecutionResult.Fail($"未实现的邮件命令: {commandName}")
            };
        }
        catch (Exception ex)
        {
            return CommandExecutionResult.Fail($"{commandName} 出错: {ex.Message}");
        }
    }

    private static CommandExecutionResult Send(string to, string subject, string body, string smtp, int port, string user, string password)
    {
        if (string.IsNullOrWhiteSpace(to)) return CommandExecutionResult.Fail("收件人为空");
        if (string.IsNullOrWhiteSpace(smtp)) return CommandExecutionResult.Fail("SMTP 服务器为空");

        using var msg = new MailMessage
        {
            From = new MailAddress(string.IsNullOrWhiteSpace(user) ? "rpa@localhost" : user),
            Subject = subject ?? "",
            Body = body ?? "",
            IsBodyHtml = false
        };
        foreach (var addr in to.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            msg.To.Add(addr.Trim());

        using var client = new SmtpClient(smtp, port)
        {
            EnableSsl = port == 465 || port == 587,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            UseDefaultCredentials = false
        };
        if (!string.IsNullOrWhiteSpace(user))
            client.Credentials = new NetworkCredential(user, password ?? "");

        client.Send(msg);
        return CommandExecutionResult.Ok($"已发送邮件至 {to}（主题：{subject}）");
    }

    private static CommandExecutionResult NotSupported(string reason)
        => CommandExecutionResult.Fail(reason);
}
