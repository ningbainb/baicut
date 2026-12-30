using System.Text.Json;

namespace BaiCut.Intelligence;

public enum AgentActivityKind { Thinking, Writing, Tool }
public sealed record AgentActivity(AgentActivityKind Kind, string Title, string Summary = "");
public sealed record AgentCompletion(bool Succeeded, string? AdditionalText, string? Error);

/// <summary>
/// Parses structured JSONL streams from Codex (`exec --json`) and Claude Code
/// (`--output-format stream-json --include-partial-messages`), mirroring DogSC's
/// AgentCLIReply + AgentTurnProgress + toolTitle mapping.
/// </summary>
public sealed class AgentCliReply
{
    private readonly List<string> _blocks = [];
    private bool? _terminalSuccess;
    private string? _result;
    private string _claudeWriting = "";
    public string? Error { get; private set; }
    public IReadOnlyList<string> Blocks => _blocks;

    private string? Record(string? raw)
    {
        string? text = raw?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        _blocks.Add(text);
        return text;
    }

    public static string ToolTitle(string raw)
    {
        string name = raw
            .Replace("mcp__baicut__", "", StringComparison.Ordinal)
            .Replace("mcp__dogsc__", "", StringComparison.Ordinal)
            .Replace("baicut.", "", StringComparison.Ordinal)
            .Replace("baicut__", "", StringComparison.Ordinal)
            .Replace("dogsc.", "", StringComparison.Ordinal)
            .Replace("dogsc__", "", StringComparison.Ordinal);
        return name switch
        {
            "project_summary" => "正在读取项目信息",
            "canvas_snapshot" => "正在看当前画面",
            "canvas_review" => "正在对照画面参数",
            "subtitles_get" => "正在读取字幕",
            "audio_transcribe" => "正在转写音频",
            "audio_analyze_edits" => "正在分析语音与停顿",
            "audio_preview_cuts" => "正在预览剪辑后的口播",
            "subtitles_set" or "subtitles_set_from_words" or "subtitles_update_text" => "正在写入字幕",
            "subtitles_align_to_speech" => "正在对齐字幕",
            "subtitles_style" => "正在调整字幕样式",
            "html_create" => "正在制作动效",
            "html_update" => "正在更新动效",
            "html_preview" => "正在预览动效",
            "template_read" => "正在查看动效模板",
            "timeline_get" or "timeline_inspect" => "正在查看时间线",
            "timeline_cut" or "timeline_update" or "timeline_split" or "timeline_move" => "正在剪辑",
            "timeline_remove" => "正在删除片段",
            "timeline_add_overlay" => "正在放置叠加素材",
            "media_append_range" => "正在选段追加视频",
            "layer_update" => "正在调整图层",
            "pointer_events" => "正在查看鼠标点击",
            "pointer_update" => "正在调整鼠标跟随",
            "zoom_add" => "正在添加缩放",
            "motion3d_add" => "正在添加 3D 运镜",
            "highlight_add" => "正在添加画面标注",
            "marker_add" => "正在添加时间线标记",
            "marker_list" => "正在读取时间线标记",
            "settings_get" => "正在查看设置",
            "settings_set" => "正在调整设置",
            "media_list" => "正在查看素材箱",
            "app_help" => "正在查看使用说明",
            _ => "正在处理"
        };
    }

    public static string ExtractSummary(JsonElement item)
    {
        if (!item.TryGetProperty("summary", out var summary) || summary.ValueKind != JsonValueKind.Array)
            return "";
        var parts = new List<string>();
        foreach (var part in summary.EnumerateArray())
        {
            if (part.ValueKind == JsonValueKind.Object &&
                part.TryGetProperty("type", out var t) && t.GetString() == "summary_text" &&
                part.TryGetProperty("text", out var txt) && txt.ValueKind == JsonValueKind.String)
            {
                string? s = txt.GetString();
                if (!string.IsNullOrEmpty(s)) parts.Add(s);
            }
        }
        string joined = string.Join("\n", parts).Trim();
        return joined.Length > 600 ? joined[^600..] : joined;
    }

    public (AgentActivity? Activity, string? Block) ConsumeCodex(JsonElement ev)
    {
        if (!ev.TryGetProperty("type", out var typeProp) || typeProp.ValueKind != JsonValueKind.String)
            return (null, null);
        string type = typeProp.GetString() ?? "";
        switch (type)
        {
            case "item.started":
            case "item.updated":
                if (ev.TryGetProperty("item", out var started) && started.ValueKind == JsonValueKind.Object)
                {
                    string kind = started.TryGetProperty("type", out var kp) ? kp.GetString() ?? "" : "";
                    AgentActivity? act = kind switch
                    {
                        "reasoning" => new(AgentActivityKind.Thinking, "正在思考", ExtractSummary(started)),
                        "mcp_tool_call" => new(AgentActivityKind.Tool, ToolTitle(started.TryGetProperty("tool", out var tp) ? tp.GetString() ?? "" : "")),
                        "command_execution" => new(AgentActivityKind.Tool, "正在运行命令"),
                        "file_change" => new(AgentActivityKind.Tool, "正在写文件"),
                        "web_search" => new(AgentActivityKind.Tool, "正在搜索资料"),
                        _ => null
                    };
                    return (act, null);
                }
                return (null, null);

            case "item.completed":
                if (ev.TryGetProperty("item", out var done) && done.ValueKind == JsonValueKind.Object)
                {
                    string kind = done.TryGetProperty("type", out var kp) ? kp.GetString() ?? "" : "";
                    return kind switch
                    {
                        "reasoning" => (new(AgentActivityKind.Thinking, "正在思考", ExtractSummary(done)), null),
                        "mcp_tool_call" or "command_execution" or "file_change" or "web_search"
                            => (new(AgentActivityKind.Thinking, "正在思考"), null),
                        "agent_message" => (null, Record(done.TryGetProperty("text", out var txt) ? txt.GetString() : null)),
                        _ => (null, null)
                    };
                }
                return (null, null);

            case "turn.completed":
                _terminalSuccess = true;
                return (null, null);

            case "turn.failed":
                _terminalSuccess = false;
                if (ev.TryGetProperty("error", out var err))
                {
                    Error = err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out var mp)
                        ? mp.GetString()
                        : err.ValueKind == JsonValueKind.String ? err.GetString() : null;
                }
                return (null, null);

            case "error":
                if (ev.TryGetProperty("message", out var em) && em.ValueKind == JsonValueKind.String)
                    Error = em.GetString();
                return (null, null);

            default:
                return (null, null);
        }
    }

    public (AgentActivity? Activity, string[] Blocks) ConsumeClaude(JsonElement ev)
    {
        if (!ev.TryGetProperty("type", out var typeProp) || typeProp.ValueKind != JsonValueKind.String)
            return (null, []);
        string type = typeProp.GetString() ?? "";
        switch (type)
        {
            case "stream_event":
                if (!ev.TryGetProperty("event", out var inner) || inner.ValueKind != JsonValueKind.Object)
                    return (null, []);
                if (inner.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object)
                {
                    if (delta.TryGetProperty("thinking", out _))
                        return (new(AgentActivityKind.Thinking, "正在思考"), []);
                    if (delta.TryGetProperty("text", out var pieceProp) && pieceProp.ValueKind == JsonValueKind.String)
                    {
                        string piece = pieceProp.GetString() ?? "";
                        _claudeWriting += piece;
                        if (_claudeWriting.Length > 400) _claudeWriting = _claudeWriting[^400..];
                        return (new(AgentActivityKind.Writing, "正在回复", _claudeWriting), []);
                    }
                }
                if (inner.TryGetProperty("content_block", out var block) && block.ValueKind == JsonValueKind.Object &&
                    block.TryGetProperty("type", out var bt) && bt.GetString() == "tool_use" &&
                    block.TryGetProperty("name", out var bn) && bn.ValueKind == JsonValueKind.String)
                {
                    _claudeWriting = "";
                    return (new(AgentActivityKind.Tool, ToolTitle(bn.GetString() ?? "")), []);
                }
                if (inner.TryGetProperty("type", out var it) && it.GetString() == "message_start")
                    _claudeWriting = "";
                return (null, []);

            case "assistant":
                var blocks = new List<string>();
                if (ev.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.Object &&
                    msg.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
                {
                    foreach (var part in content.EnumerateArray())
                    {
                        if (part.ValueKind == JsonValueKind.Object &&
                            part.TryGetProperty("type", out var pt) && pt.GetString() == "text" &&
                            part.TryGetProperty("text", out var txt) && txt.ValueKind == JsonValueKind.String)
                        {
                            if (Record(txt.GetString()) is { } recorded)
                            {
                                _claudeWriting = "";
                                blocks.Add(recorded);
                            }
                        }
                    }
                }
                return (null, blocks.ToArray());

            case "result":
                _result = ev.TryGetProperty("result", out var rp) && rp.ValueKind == JsonValueKind.String ? rp.GetString() : null;
                bool isError = ev.TryGetProperty("is_error", out var ie) && ie.ValueKind == JsonValueKind.True;
                string? subtype = ev.TryGetProperty("subtype", out var st) && st.ValueKind == JsonValueKind.String ? st.GetString() : null;
                bool failed = isError || (subtype?.StartsWith("error", StringComparison.Ordinal) == true);
                _terminalSuccess = !failed;
                if (failed)
                {
                    var errs = new List<string>();
                    if (!string.IsNullOrWhiteSpace(_result)) errs.Add(_result);
                    if (ev.TryGetProperty("errors", out var ea) && ea.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var e in ea.EnumerateArray())
                            if (e.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(e.GetString()))
                                errs.Add(e.GetString()!);
                    }
                    Error = string.Join("\n", errs);
                }
                return (null, []);

            default:
                return (null, []);
        }
    }

    public AgentCompletion Finish(int exitCode, string? lastMessageFile = null)
    {
        string? fileText = lastMessageFile?.Trim();
        bool hasFile = !string.IsNullOrEmpty(fileText);
        bool succeeded = exitCode == 0 && (_terminalSuccess ?? hasFile);
        return new AgentCompletion(
            succeeded,
            succeeded ? AdditionalText(hasFile ? fileText : _result, _blocks) : null,
            Error);
    }

    public static string? AdditionalText(string? raw, IReadOnlyList<string> blocks)
    {
        string? text = raw?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (blocks.Count > 0 && string.Equals(text, blocks[^1], StringComparison.Ordinal)) return null;
        if (blocks.Count > 1)
        {
            string combined = string.Join("\n\n", blocks);
            if (string.Equals(combined, text, StringComparison.Ordinal) ||
                combined.EndsWith("\n\n" + text, StringComparison.Ordinal))
                return null;
        }
        return text;
    }
}
