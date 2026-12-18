namespace SystemMonitor.Core.Engines;

public sealed record CallHelpSnippet(string Title, string Body);

/// <summary>调用助手：endpoint + 客户端配置 + curl/Python 示例，每段可复制。单引擎，只服务 RustingStrata。</summary>
public static class CallHelpProvider
{
    public static List<CallHelpSnippet> For(string? model) => Strata(model ?? "Qwen4-35B-A3B");

    private static List<CallHelpSnippet> Strata(string model) => new()
    {
        new("OpenAI 兼容 /v1", $"{EngineInfo.Endpoint}/v1"),
        new("图形客户端（Cherry Studio 等）", $@"API 地址: {EngineInfo.Endpoint}/v1  ← 必须带 /v1
（客户端按「地址+/models」取模型列表；根地址会返回内置聊天页而不是模型列表）
API 协议: OpenAI Chat Completions
API 密钥: 任意非空（如 strata；引擎默认没开 --api-key）
模型 ID: 与所选一致，如 {model}
改好地址后点「获取可用模型」自动列模型"),
        new("Anthropic 兼容", $@"Base URL: {EngineInfo.Endpoint}
路径: /v1/messages（Claude Code 等直接可用）"),
        new("curl", $@"curl {EngineInfo.Endpoint}/v1/chat/completions \
  -H ""Content-Type: application/json"" \
  -d '{{""model"": ""{model}"", ""messages"": [{{""role"": ""user"", ""content"": ""你好""}}]}}'"),
        new("Python（openai SDK）", $@"from openai import OpenAI
client = OpenAI(base_url=""{EngineInfo.Endpoint}/v1"", api_key=""strata"")
r = client.chat.completions.create(model=""{model}"",
    messages=[{{""role"": ""user"", ""content"": ""你好""}}])
print(r.choices[0].message.content)"),
        new("opencode 配置", $@"{{
  ""provider"": {{
    ""strata"": {{
      ""npm"": ""@ai-sdk/openai-compatible"",
      ""options"": {{ ""baseURL"": ""{EngineInfo.Endpoint}/v1"" }},
      ""models"": {{ ""{model}"": {{ ""name"": ""{model}"" }} }}
    }}
  }}
}}"),
        new("Claude Code", $@"ANTHROPIC_BASE_URL={EngineInfo.Endpoint}
claude"),
        new("响应里的 usage 字段", @"usage.prompt_tokens_details.cached_tokens 表示命中前缀缓存的量
timings.predicted_per_second 就是这次请求的实测 decode 速度（tok/s）
面板的四格指标优先取 --usage-log 的 JSON，不依赖解析文本"),
    };
}
