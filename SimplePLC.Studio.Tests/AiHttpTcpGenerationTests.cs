using System.Linq;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Unit tests kiểm thử khả năng AI hỏi đáp, phân tích JSON và sinh sơ đồ khối FBD cho HTTP_CLIENT và TCP_CLIENT.
/// </summary>
public class AiHttpTcpGenerationTests
{
    [Fact]
    public void AiPromptBuilder_IncludesHttpAndTcpBlockSpecifications()
    {
        var promptEn = AiPromptBuilder.BuildCompactKernel(isEnglish: true);
        var promptVi = AiPromptBuilder.BuildCompactKernel(isEnglish: false);

        Assert.Contains("HTTP_CLIENT", promptEn);
        Assert.Contains("TCP_CLIENT", promptEn);
        Assert.Contains("HTTP_CLIENT", promptVi);
        Assert.Contains("TCP_CLIENT", promptVi);
    }

    [Fact]
    public void AiRuleParserAndDraftTransaction_HttpAndTcpJson_GeneratesNodesAndWires()
    {
        const string aiResponse = """
            ```json:rules
            [
              {
                "type": "HTTP_CLIENT",
                "in": "DI0",
                "url": "https://mes.factory.local/api/alarm",
                "method": "PUT",
                "narrative": "Send alarm webhook when DI0 rises"
              },
              {
                "type": "TCP_CLIENT",
                "in": "DI1",
                "host": "10.0.10.25",
                "tcp_port": 9100,
                "framing": "LF",
                "narrative": "Stream TCP packet on DI1"
              }
            ]
            ```
            """;

        var rules = AiRuleParser.ExtractRules(aiResponse, out _);
        Assert.Equal(2, rules.Count);

        var tx = AiChatViewModel.ConvertRulesToDraftTransaction(rules, startY: 100, isAppEnglish: true);

        var httpDraft = Assert.Single(tx.AddedNodes, n => n.NodeType == "HttpClient");
        Assert.Equal("https://mes.factory.local/api/alarm", httpDraft.HttpUrl);
        Assert.Equal("PUT", httpDraft.HttpMethod);
        Assert.Contains(tx.AddedWires, w => w.TargetNodeId == httpDraft.Id && w.TargetPort == "Trig");

        var tcpDraft = Assert.Single(tx.AddedNodes, n => n.NodeType == "TcpClient");
        Assert.Equal("10.0.10.25", tcpDraft.TcpRemoteHost);
        Assert.Equal(9100, tcpDraft.TcpRemotePort);
        Assert.Equal("LF", tcpDraft.TcpFramingDelimiter);
        Assert.Contains(tx.AddedWires, w => w.TargetNodeId == tcpDraft.Id && w.TargetPort == "Send");
    }

    [Fact]
    public void LogicEditor_ApplyDraftTransaction_MaterializesHttpAndTcpNodesWithWires()
    {
        const string aiResponse = """
            ```json:rules
            [
              {
                "type": "HTTP_CLIENT",
                "in": "DI0",
                "url": "http://127.0.0.1:8080/hook",
                "method": "POST"
              },
              {
                "type": "TCP_CLIENT",
                "in": "DI1",
                "host": "127.0.0.1",
                "tcp_port": 9200,
                "framing": "Custom"
              }
            ]
            ```
            """;

        var rules = AiRuleParser.ExtractRules(aiResponse, out _);
        var tx = AiChatViewModel.ConvertRulesToDraftTransaction(rules, startY: 100, isAppEnglish: true);

        var tagCatalog = new TagCatalogViewModel();
        var editor = new LogicEditorViewModel(tagCatalog);
        editor.Nodes.Clear();
        editor.Connections.Clear();

        editor.ApplyAiProposalToCanvas(tx);

        var httpNode = Assert.Single(editor.Nodes.OfType<HttpClientNodeViewModel>());
        Assert.Equal("http://127.0.0.1:8080/hook", httpNode.Url);
        Assert.Equal("POST", httpNode.Method);
        Assert.Contains(editor.Connections, c => c.Target?.Node == httpNode && c.Target == httpNode.TrigConnector);

        var tcpNode = Assert.Single(editor.Nodes.OfType<TcpClientNodeViewModel>());
        Assert.Equal("127.0.0.1", tcpNode.RemoteHost);
        Assert.Equal((ushort)9200, tcpNode.RemotePort);
        Assert.Equal("Custom", tcpNode.FramingDelimiter);
        Assert.Contains(editor.Connections, c => c.Target?.Node == tcpNode && c.Target == tcpNode.SendConnector);
    }
}
