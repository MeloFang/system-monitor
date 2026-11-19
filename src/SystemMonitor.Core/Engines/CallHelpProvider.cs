namespace SystemMonitor.Core.Engines;

public sealed record CallHelpSnippet(string Title, string Body);

/// <summary>各引擎的调用助手：endpoint + 客户端配置 + curl/Python 示例，每段可复制。</summary>
public static class CallHelpProvider
{
    public static List<CallHelpSnippet> For(EngineKind kind, string? model)
    {
        return kind == EngineKind.Ollama ? Ollama(model ?? "gpt-oss:20b") : Strata(model ?? "qwen36");
    }

    private static List<CallHelpSnippet> Ollama(string model) => new()
    {
        new("Base URL（OpenAI 兼容）", $"{EngineInfo.OllamaEndpoint}/v1"),
        new("图形客户端（Cherry Studio 等）", $@"API 地址: {EngineInfo.OllamaEndpoint}/v1  ← 必须带 /v1
（客户端按「地址+/models」取模型列表；Ollama 根地址 /models 会 404）
API 协议: OpenAI Chat Completions
API 密钥: 任意非空（如 ollama）
模型 ID: 与 tag 逐字一致，如 {model}
改好地址后点「获取可用模型」自动列模型"),
        new("curl", $@"curl {EngineInfo.OllamaEndpoint}/v1/chat/completions \
  -H ""Content-Type: application/json"" \
  -d '{{""model"": ""{model}"", ""messages"": [{{""role"": ""user"", ""content"": ""你好""}}]}}'"),
        new("Python（openai SDK）", $@"from openai import OpenAI
client = OpenAI(base_url=""{EngineInfo.OllamaEndpoint}/v1"", api_key=""ollama"")
r = client.chat.completions.create(model=""{model}"",
    messages=[{{""role"": ""user"", ""content"": ""你好""}}])
print(r.choices[0].message.content)"),
        new("opencode 配置", $@"{{
  ""provider"": {{
    ""ollama"": {{
      ""npm"": ""@ai-sdk/openai-compatible"",
      ""options"": {{ ""baseURL"": ""{EngineInfo.OllamaEndpoint}/v1"" }},
      ""models"": {{ ""{model}"": {{ ""name"": ""{model}"" }} }}
    }}
  }}
}}"),
        new("Claude Code", $@"ANTHROPIC_BASE_URL={EngineInfo.OllamaEndpoint}
ANTHROPIC_MODEL={model}
claude"),
    };

    private static List<CallHelpSnippet> Strata(string model) => new()
    {
        new("OpenAI 兼容 /v1", $"{EngineInfo.StrataEndpoint}/v1"),
        new("图形客户端（Cherry Studio 等）", $@"API 地址: {EngineInfo.StrataEndpoint}/v1  ← 必须带 /v1
（客户端按「地址+/models」取模型列表；根地址 /models 会 404）
API 协议: OpenAI Chat Completions
API 密钥: 任意非空（如 strata）
模型 ID: 与所选一致，如 {model}"),
        new("Anthropic 根地址", EngineInfo.StrataEndpoint),
        new("curl", $@"curl {EngineInfo.StrataEndpoint}/v1/chat/completions \
  -H ""Content-Type: application/json"" \
  -d '{{""model"": ""{model}"", ""messages"": [{{""role"": ""user"", ""content"": ""你好""}}]}}'"),
        new("Python（openai SDK）", $@"from openai import OpenAI
client = OpenAI(base_url=""{EngineInfo.StrataEndpoint}/v1"", api_key=""strata"")
r = client.chat.completions.create(model=""{model}"",
    messages=[{{""role"": ""user"", ""content"": ""你好""}}])
print(r.choices[0].message.content)"),
        new("opencode 一键接入", "strata connect opencode --write --yes"),
        new("opencode 注意", @"命令必须带 --write --yes，否则只预览不写盘（模型列表找不到 Strata）
connect 会写 limit.input=126976（缺它 OpenCode 不会压缩对话）
首次启动需联网下载 npm 插件，可能超一分钟
脚本/SSH 里用：opencode run ""任务"" < /dev/null
系统提示与工具约占 7.4K tokens 窗口"),
        new("Claude Code", $@"ANTHROPIC_BASE_URL={EngineInfo.StrataEndpoint}
claude"),
    };
}
