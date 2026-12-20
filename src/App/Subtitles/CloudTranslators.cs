using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ArnoA2.App;

/// <summary>A translation, or why there is none.</summary>
public sealed record CloudAnswer(string? Text, string Problem = "");

/// <summary>
/// Translating through a language model on Groq or Google's Gemini, both with a free API key that
/// needs no card. Only the recognised text is sent. Their models change often, so the list is
/// read from each service with the key, and a good one is picked when the saved one is gone.
/// </summary>
public static class CloudTranslators
{
    public const string Groq = "Groq", Gemini = "Gemini";
    // Picked when they're offered: quick, and good with Korean. On 2026-11-27 Groq listed
    // gpt-oss-120b as a production model and Gemini 3.5 Flash-Lite was stable.
    public const string GroqDefault = "openai/gpt-oss-120b", GeminiDefault = "gemini-3.5-flash-lite";

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    // Korean and other text is sent as it is, not as \u escapes.
    static readonly JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    static string Instruction(string language) =>
        "You translate short lines of voice chat from an online game (AION 2) into " + language + ". Reply with the translation only.";

    public static Task<CloudAnswer> Translate(string service, string text, string language, string key, string model, HttpMessageHandler? handler = null) =>
        service == Gemini ? AskGemini(text, language, key, model, handler) : AskGroq(text, language, key, model, handler);

    static async Task<CloudAnswer> AskGroq(string text, string language, string key, string model, HttpMessageHandler? handler)
    {
        JsonObject Body(bool lowReasoning)
        {
            var body = new JsonObject
            {
                ["model"] = model,
                ["temperature"] = 0,
                ["messages"] = new JsonArray(
                    new JsonObject { ["role"] = "system", ["content"] = Instruction(language) },
                    new JsonObject { ["role"] = "user", ["content"] = text })
            };
            // Reasoning models think before answering; a little is plenty for a line.
            if (lowReasoning)
                body["reasoning_effort"] = "low";
            return body;
        }

        bool reasons = model.Contains("gpt-oss", StringComparison.OrdinalIgnoreCase);
        var (code, json) = await Post("https://api.groq.com/openai/v1/chat/completions", Body(reasons), r => r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key), handler);
        if (code == HttpStatusCode.BadRequest && reasons)
            (code, json) = await Post("https://api.groq.com/openai/v1/chat/completions", Body(false), r => r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key), handler);
        if (code != HttpStatusCode.OK)
            return new(null, Problem(Groq, code, json));
        string? answer = json?["choices"]?[0]?["message"]?["content"]?.GetValue<string>();
        return Answer(answer);
    }

    static async Task<CloudAnswer> AskGemini(string text, string language, string key, string model, HttpMessageHandler? handler)
    {
        JsonObject Body(bool lowThinking)
        {
            var config = new JsonObject { ["temperature"] = 0 };
            if (lowThinking)
                config["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = "low" };
            return new JsonObject
            {
                ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = Instruction(language) }) },
                ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = text }) }),
                ["generationConfig"] = config
            };
        }

        string url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";
        // The key goes in a header, never in the address.
        void Sign(HttpRequestMessage r) => r.Headers.Add("x-goog-api-key", key);
        var (code, json) = await Post(url, Body(true), Sign, handler);
        if (code == HttpStatusCode.BadRequest)
            (code, json) = await Post(url, Body(false), Sign, handler);
        if (code != HttpStatusCode.OK)
            return new(null, Problem(Gemini, code, json));
        var parts = json?["candidates"]?[0]?["content"]?["parts"]?.AsArray();
        string? answer = parts == null ? null : string.Concat(parts.Where(p => p?["thought"]?.GetValue<bool>() != true).Select(p => p?["text"]?.GetValue<string>()));
        return Answer(answer);
    }

    static CloudAnswer Answer(string? text)
    {
        // Some models still write out their thinking in the answer.
        if (text != null)
            text = System.Text.RegularExpressions.Regex.Replace(text, @"<think>.*?</think>", "", System.Text.RegularExpressions.RegexOptions.Singleline).Trim();
        return string.IsNullOrEmpty(text) ? new(null, "the answer was empty") : new(text);
    }

    static string Problem(string service, HttpStatusCode? code, JsonNode? json) => code switch
    {
        null => $"{service} didn't answer: check the connection",
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => $"{service} refused the API key",
        HttpStatusCode.TooManyRequests => $"{service}'s free limit is used up for now; lines show untranslated until it resets",
        HttpStatusCode.NotFound => $"{service} doesn't have that model any more: pick another",
        _ => $"{service} answered {(int)code}" + (Message(json) is { Length: > 0 } m ? ": " + m : "")
    };

    static string? Message(JsonNode? json)
    {
        try
        {
            return json?["error"]?["message"]?.GetValue<string>();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    static async Task<(HttpStatusCode? Code, JsonNode? Json)> Post(string url, JsonObject body, Action<HttpRequestMessage> sign, HttpMessageHandler? handler) =>
        await Send(() =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body.ToJsonString(Plain), Encoding.UTF8, "application/json") };
            sign(request);
            return request;
        }, handler);

    static async Task<(HttpStatusCode? Code, JsonNode? Json)> Send(Func<HttpRequestMessage> make, HttpMessageHandler? handler)
    {
        using var own = handler == null ? null : new HttpClient(handler);
        try
        {
            using var request = make();
            using var response = await (own ?? Http).SendAsync(request);
            string text = await response.Content.ReadAsStringAsync();
            JsonNode? json;
            try
            {
                json = JsonNode.Parse(text);
            }
            catch (JsonException)
            {
                json = null;
            }

            return (response.StatusCode, json);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return (null, null);
        }
    }

    /// <summary>The chat models the key can use, or null when the service can't be asked.</summary>
    public static async Task<string[]?> Models(string service, string key, HttpMessageHandler? handler = null)
    {
        if (key.Length == 0)
            return null;
        try
        {
            if (service == Gemini)
            {
                var (code, json) = await Send(() =>
                {
                    var r = new HttpRequestMessage(HttpMethod.Get, "https://generativelanguage.googleapis.com/v1beta/models?pageSize=1000");
                    r.Headers.Add("x-goog-api-key", key);
                    return r;
                }, handler);
                if (code != HttpStatusCode.OK)
                    return null;
                return json?["models"]?.AsArray()
                    .Where(m => m?["supportedGenerationMethods"]?.AsArray().Any(g => g?.GetValue<string>() == "generateContent") == true)
                    .Select(m => m!["name"]!.GetValue<string>().Replace("models/", ""))
                    .Where(n => n.StartsWith("gemini", StringComparison.Ordinal) && !Unsuited.Any(u => n.Contains(u, StringComparison.Ordinal)))
                    .Order().ToArray();
            }
            else
            {
                var (code, json) = await Send(() =>
                {
                    var r = new HttpRequestMessage(HttpMethod.Get, "https://api.groq.com/openai/v1/models");
                    r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                    return r;
                }, handler);
                if (code != HttpStatusCode.OK)
                    return null;
                return json?["data"]?.AsArray()
                    .Where(m => m?["active"]?.GetValue<bool>() != false)
                    .Select(m => m!["id"]!.GetValue<string>())
                    .Where(n => !Unsuited.Any(u => n.Contains(u, StringComparison.OrdinalIgnoreCase)))
                    .Order().ToArray();
            }
        }
        catch (Exception e) when (e is InvalidOperationException or NullReferenceException or FormatException)
        {
            return null;
        }
    }

    // Models that don't write text replies: speech, pictures, safety checks, embeddings.
    static readonly string[] Unsuited = { "whisper", "tts", "guard", "embedding", "image", "audio", "live", "vision", "orpheus", "playai" };

    /// <summary>The saved model when it's still offered, else the default, else the first like it.</summary>
    public static string Pick(string service, string saved, string[]? offered)
    {
        string preferred = service == Gemini ? GeminiDefault : GroqDefault;
        if (offered == null || offered.Length == 0)
            return saved.Length > 0 ? saved : preferred;
        if (offered.Contains(saved))
            return saved;
        if (offered.Contains(preferred))
            return preferred;
        string like = service == Gemini ? "flash-lite" : "gpt-oss-120b";
        return offered.Where(m => m.Contains(like) && !m.Contains("preview")).OrderDescending().FirstOrDefault() ?? offered[0];
    }
}
