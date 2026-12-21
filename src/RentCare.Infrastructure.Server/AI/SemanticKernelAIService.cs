using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using RentCare.Application.Contracts;
using RentCare.Application.Interfaces;
using RentCare.Domain.Enums;
using RentCare.Infrastructure.AI;

namespace RentCare.Infrastructure.Server.AI;

public sealed class AiOptions
{
    /// <summary>"None" (retrieval only), "OpenAI" or "AzureOpenAI".</summary>
    public string Provider { get; set; } = "None";
    public string Model { get; set; } = "gpt-4o-mini";
    public string? Endpoint { get; set; }
    /// <summary>Read from environment variable AI__ApiKey — never commit it.</summary>
    public string? ApiKey { get; set; }
}

/// <summary>
/// RAG assistant using Microsoft Semantic Kernel:
///   1. Retrieve approved knowledge chunks visible to the caller's role (IKnowledgeRetriever)
///   2. Ground the system prompt with those chunks and cite them
///   3. Ask the chat model; refuse to answer beyond the sources
/// Requires AI:Provider and AI:ApiKey. Untested against a live model in this repository (no credentials were available).
/// </summary>
public sealed class SemanticKernelAIService(
    Kernel kernel, AiOptions options, IKnowledgeRetriever retriever, ICurrentUserContext current,
    IMaintenanceRequestService requests, ILogger<SemanticKernelAIService> logger) : IAIService
{
    public string Mode => $"Semantic Kernel · {options.Model}";

    private const string SystemPrompt = """
        You are the RentCare maintenance assistant for tenants, maintenance workers and property managers.
        Answer ONLY using the numbered sources provided. If the sources do not contain the answer, say you don't know
        and suggest contacting the property manager or reporting a maintenance request.
        Always put safety first: for gas smells, sparking electrics or flooding, give the emergency steps from the sources.
        Keep answers under 150 words, use short paragraphs or bullet points, and cite sources like [1].
        """;

    public async Task<AiAnswerDto> AskAsync(AiChatRequest request, CancellationToken ct = default)
    {
        var role = current.User?.Role ?? UserRole.Tenant;
        var chunks = await retriever.SearchAsync(request.Question, role, 4, ct);

        var history = new ChatHistory(SystemPrompt);
        var context = new StringBuilder("Sources:\n");
        for (var i = 0; i < chunks.Count; i++) context.Append($"[{i + 1}] {chunks[i].DocumentTitle}: {chunks[i].Text}\n");
        history.AddSystemMessage(chunks.Count == 0 ? "Sources: (none found)" : context.ToString());
        foreach (var m in request.History.TakeLast(6))
        {
            if (m.Role == "user") history.AddUserMessage(m.Content); else history.AddAssistantMessage(m.Content);
        }
        history.AddUserMessage(request.Question);

        try
        {
            var chat = kernel.GetRequiredService<IChatCompletionService>();
            var reply = await chat.GetChatMessageContentAsync(history, cancellationToken: ct);
            return new AiAnswerDto(reply.Content ?? "", chunks.Select(c => new AiSourceDto(c.DocumentId, c.DocumentTitle, c.Text.Length > 220 ? c.Text[..219] + "…" : c.Text, c.Score)).ToList(), Mode, []);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "AI provider call failed; falling back to retrieval-only answer.");
            var fallback = new RetrievalOnlyAIService(retriever, current, requests);
            return await fallback.AskAsync(request, ct);
        }
    }

    public async Task<TriageSuggestionDto> SuggestTriageAsync(string title, string description, CancellationToken ct = default)
    {
        // Rules give a deterministic baseline; the LLM refines the explanation only. Category/priority stay rule-based
        // so that triage is predictable and testable. Ahmed may switch to function-calling for structured output.
        var baseline = TriageRules.Suggest(title, description);
        try
        {
            var chat = kernel.GetRequiredService<IChatCompletionService>();
            var history = new ChatHistory("Explain in one sentence why this maintenance issue fits the given category and priority.");
            history.AddUserMessage($"Issue: {title}. {description}\nCategory: {baseline.Category}. Priority: {baseline.Priority}.");
            var reply = await chat.GetChatMessageContentAsync(history, cancellationToken: ct);
            return baseline with { Reason = reply.Content ?? baseline.Reason };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Triage explanation failed; returning rule-based result.");
            return baseline;
        }
    }

    public async Task<string> SummariseRequestAsync(Guid requestId, CancellationToken ct = default)
    {
        var r = await requests.GetByIdAsync(requestId, ct);
        var sb = new StringBuilder($"Request {r.Summary.ReferenceNumber}: {r.Summary.Title}. {r.Description}\nTimeline:\n");
        foreach (var t in r.Timeline) sb.Append($"- {t.OccurredAt:u} {t.Title} by {t.ActorName}. {t.Note}\n");
        var chat = kernel.GetRequiredService<IChatCompletionService>();
        var history = new ChatHistory("Summarise this maintenance request history for a property manager in 3 sentences.");
        history.AddUserMessage(sb.ToString());
        var reply = await chat.GetChatMessageContentAsync(history, cancellationToken: ct);
        return reply.Content ?? "";
    }
}

public static class SemanticKernelSetup
{
    /// <summary>Builds a Kernel for the configured provider, or null when AI is not configured.</summary>
    public static Kernel? TryBuildKernel(AiOptions o)
    {
        if (string.IsNullOrWhiteSpace(o.ApiKey) || o.Provider is "None" or "") return null;
        var builder = Kernel.CreateBuilder();
        switch (o.Provider)
        {
            case "OpenAI":
                builder.AddOpenAIChatCompletion(o.Model, o.ApiKey);
                break;
            case "AzureOpenAI":
                builder.AddAzureOpenAIChatCompletion(o.Model, o.Endpoint ?? throw new InvalidOperationException("AI:Endpoint is required for AzureOpenAI."), o.ApiKey);
                break;
            default:
                throw new InvalidOperationException($"Unknown AI provider '{o.Provider}'.");
        }
        return builder.Build();
    }
}
