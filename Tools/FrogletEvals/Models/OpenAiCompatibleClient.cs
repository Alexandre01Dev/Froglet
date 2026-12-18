using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Froglet.Evals.Models;

/// <summary>
/// A model behind an OpenAI-compatible <c>POST {baseUrl}/chat/completions</c>: what llama.cpp, Ollama, LM Studio and
/// vLLM serve for local models. The key, when one is needed, comes from the environment variable the profile names.
/// </summary>
/// <example>
/// <code>
/// IModelClient model = new OpenAiCompatibleClient(new ModelProfile(
///     "local", "openai", BaseUrl: "http://localhost:8080/v1", Model: "qwen2.5-coder"));
/// </code>
/// </example>
public sealed class OpenAiCompatibleClient : IModelClient
{
    private readonly ModelProfile _profile;
    private readonly HttpClient _http;
    private readonly Uri _endpoint;

    /// <param name="handler">Replaces the network, for tests.</param>
    public OpenAiCompatibleClient(ModelProfile profile, HttpMessageHandler? handler = null)
    {
        _profile = profile;
        if (string.IsNullOrWhiteSpace(profile.BaseUrl) || !Uri.TryCreate(profile.BaseUrl.TrimEnd('/') + "/chat/completions", UriKind.Absolute, out Uri? endpoint))
            throw new EvalException($"Model '{profile.Name}': 'baseUrl' is missing or not a URL.");
        if (string.IsNullOrWhiteSpace(profile.Model))
            throw new EvalException($"Model '{profile.Name}': 'model' is missing.");
        _endpoint = endpoint;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(profile.TimeoutSeconds);
    }

    public string Name => _profile.Name;

    /// <summary>The waits before the second and third try of a request that failed or was refused for now (429, 5xx).</summary>
    internal IReadOnlyList<TimeSpan> RetryDelays { get; init; } = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8)];

    public async Task<ModelReply> CompleteAsync(ModelRequest request, CancellationToken cancellationToken)
    {
        JsonArray messages = [new JsonObject { ["role"] = "system", ["content"] = request.System }];
        foreach (ModelMessage message in request.Messages)
            messages.Add(new JsonObject { ["role"] = message.Role, ["content"] = message.Text });
        JsonObject body = new()
        {
            ["model"] = _profile.Model,
            ["messages"] = messages,
            ["max_tokens"] = _profile.MaxOutputTokens,
        };
        if (_profile.Temperature is { } temperature)
            body["temperature"] = temperature;
        string payload = body.ToJsonString();

        for (int attempt = 0; ; attempt++)
        {
            using HttpRequestMessage message = new(HttpMethod.Post, _endpoint)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            };
            if (_profile.ApiKeyEnv is { } variable && Environment.GetEnvironmentVariable(variable) is { Length: > 0 } key)
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);

            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(message, cancellationToken);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                if (attempt < RetryDelays.Count)
                {
                    await Task.Delay(RetryDelays[attempt], cancellationToken);
                    continue;
                }
                throw new ModelException($"{_endpoint} did not answer: {exception.Message}");
            }

            using (response)
            {
                string text = await response.Content.ReadAsStringAsync(cancellationToken);
                bool retryable = response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500;
                if (retryable && attempt < RetryDelays.Count)
                {
                    await Task.Delay(RetryDelays[attempt], cancellationToken);
                    continue;
                }
                if (!response.IsSuccessStatusCode)
                    throw new ModelException($"{_endpoint} answered {(int)response.StatusCode}: {Excerpt(text)}");
                return Parse(text);
            }
        }
    }

    internal static ModelReply Parse(string json)
    {
        try
        {
            JsonNode? root = JsonNode.Parse(json);
            JsonNode? first = root?["choices"] is JsonArray { Count: > 0 } choices ? choices[0] : null;
            string? content = first?["message"]?["content"]?.GetValue<string>();
            if (content is null)
                throw new ModelException($"The reply has no choices[0].message.content: {Excerpt(json)}");
            JsonNode? usage = root?["usage"];
            return new ModelReply(content, usage?["prompt_tokens"]?.GetValue<int>(), usage?["completion_tokens"]?.GetValue<int>());
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            throw new ModelException($"The reply is not the expected JSON ({exception.Message}): {Excerpt(json)}");
        }
    }

    private static string Excerpt(string text) => text.Length <= 300 ? text : text[..300] + "…";
}
