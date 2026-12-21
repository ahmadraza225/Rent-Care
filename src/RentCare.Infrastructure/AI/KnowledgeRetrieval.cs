using System.Text;
using System.Text.RegularExpressions;
using RentCare.Application.Contracts;
using RentCare.Application.Interfaces;
using RentCare.Domain.Entities;
using RentCare.Domain.Enums;

namespace RentCare.Infrastructure.AI;

/// <summary>
/// Lexical (BM25-style) retriever over approved knowledge documents. Used in demo mode and as a
/// fallback when no vector store is configured. Production RAG should use embeddings (pgvector) — see handoff §I.
/// </summary>
public sealed class LexicalKnowledgeRetriever(Func<IEnumerable<Document>> documents) : IKnowledgeRetriever
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the","a","an","and","or","of","to","in","on","for","is","are","be","it","my","i","me","we","you","your","do","does","how","what",
        "when","if","can","should","with","at","from","this","that","there","as","by","not","no","will","get","have","has","who","why","which"
    };

    public static IEnumerable<string> Tokenize(string text) =>
        Regex.Matches(text.ToLowerInvariant(), "[a-z0-9]+").Select(m => Stem(m.Value)).Where(t => t.Length > 1 && !StopWords.Contains(t));

    private static string Stem(string t) =>
        t.Length > 4 && t.EndsWith("ing") ? t[..^3] :
        t.Length > 3 && t.EndsWith("es") ? t[..^2] :
        t.Length > 3 && t.EndsWith('s') ? t[..^1] : t;

    public static bool VisibleTo(Document d, UserRole audience) => audience switch
    {
        UserRole.Manager or UserRole.Admin => true,
        UserRole.Tenant => d.Visibility is DocumentVisibility.Tenants or DocumentVisibility.Everyone,
        _ => d.Visibility is DocumentVisibility.Workers or DocumentVisibility.Everyone
    };

    public Task<IReadOnlyList<KnowledgeChunk>> SearchAsync(string query, UserRole audience, int top = 4, CancellationToken ct = default)
    {
        var chunks = documents()
            .Where(d => d.IsKnowledgeSource && !string.IsNullOrWhiteSpace(d.ExtractedText) && VisibleTo(d, audience))
            .SelectMany(d => d.ExtractedText!.Split(["\n\n", "\r\n\r\n"], StringSplitOptions.RemoveEmptyEntries)
                .Select(p => (Doc: d, Text: p.Trim(), Tokens: Tokenize(p).ToList())))
            .Where(c => c.Tokens.Count > 0)
            .ToList();
        if (chunks.Count == 0) return Task.FromResult<IReadOnlyList<KnowledgeChunk>>([]);

        var queryTerms = Tokenize(query).Distinct().ToList();
        var avgLen = chunks.Average(c => c.Tokens.Count);
        var df = queryTerms.ToDictionary(t => t, t => chunks.Count(c => c.Tokens.Contains(t)));
        const double k1 = 1.4, b = 0.75;

        var scored = chunks.Select(c =>
        {
            double score = 0;
            foreach (var term in queryTerms)
            {
                var tf = c.Tokens.Count(t => t == term);
                if (tf == 0 || df[term] == 0) continue;
                var idf = Math.Log(1 + (chunks.Count - df[term] + 0.5) / (df[term] + 0.5));
                score += idf * tf * (k1 + 1) / (tf + k1 * (1 - b + b * c.Tokens.Count / avgLen));
            }
            // Small boost when a query term appears in the document title
            if (queryTerms.Any(q => Tokenize(c.Doc.Title).Contains(q))) score *= 1.15;
            return new KnowledgeChunk(c.Doc.Id, c.Doc.Title, c.Text, Math.Round(score, 3));
        })
        .Where(c => c.Score > 0.2)
        .OrderByDescending(c => c.Score)
        .Take(top)
        .ToList();
        return Task.FromResult<IReadOnlyList<KnowledgeChunk>>(scored);
    }
}

/// <summary>Rule-based triage used by the demo assistant and as a fallback for the LLM-backed service.</summary>
public static class TriageRules
{
    private static readonly (MaintenanceCategory Category, string[] Keywords)[] CategoryKeywords =
    [
        (MaintenanceCategory.Plumbing, ["leak", "leaking", "pipe", "tap", "toilet", "cistern", "drain", "sink", "shower", "flood", "water", "blocked", "drip"]),
        (MaintenanceCategory.Electrical, ["socket", "spark", "electric", "wiring", "fuse", "breaker", "light", "switch", "power", "intercom", "alarm"]),
        (MaintenanceCategory.Heating, ["boiler", "radiator", "heating", "hot water", "thermostat", "pressure", "cold"]),
        (MaintenanceCategory.AirConditioning, ["air con", "aircon", "air conditioning", "ac unit", "cooling", "ac "]),
        (MaintenanceCategory.Appliances, ["oven", "fridge", "freezer", "dishwasher", "washing machine", "dryer", "hob", "extractor", "microwave"]),
        (MaintenanceCategory.StructuralDamage, ["crack", "mould", "mold", "damp", "window", "door", "ceiling", "wall", "roof", "floor"]),
        (MaintenanceCategory.PestControl, ["mice", "mouse", "rat", "cockroach", "wasp", "bed bug", "pest", "droppings", "ants"]),
        (MaintenanceCategory.Cleaning, ["clean", "stain", "spill", "rubbish", "dirty", "graffiti"]),
    ];

    private static readonly string[] EmergencyWords = ["gas", "spark", "burning", "smoke", "flood", "no hot water", "no heating", "can't lock", "cannot lock", "exposed wire", "sewage"];
    private static readonly string[] HighWords = ["leak", "leaking", "broken", "not working", "mould", "won't lock", "no power", "overflow"];

    public static TriageSuggestionDto Suggest(string title, string description)
    {
        var text = $" {title} {description} ".ToLowerInvariant();
        var scores = CategoryKeywords.Select(c => (c.Category, Score: c.Keywords.Count(k => text.Contains(k)))).OrderByDescending(x => x.Score).ToList();
        var best = scores[0];
        var category = best.Score == 0 ? MaintenanceCategory.Other : best.Category;
        var confidence = best.Score == 0 ? 0.3 : Math.Min(0.95, 0.5 + 0.15 * best.Score - 0.1 * scores.Count(s => s.Score == best.Score && s.Category != best.Category));

        var emergency = EmergencyWords.FirstOrDefault(text.Contains);
        var high = HighWords.FirstOrDefault(text.Contains);
        var priority = emergency is not null ? Priority.Emergency : high is not null ? Priority.High : text.Contains("cosmetic") || text.Contains("minor") ? Priority.Low : Priority.Medium;

        string? safety = emergency switch
        {
            "gas" => "If you smell gas: don't use switches or flames, open windows, leave the property and call 0800 111 999.",
            "spark" or "burning" or "smoke" or "exposed wire" => "Switch off the circuit at the consumer unit and don't use the socket or fitting.",
            "flood" => "Turn off the water at the stopcock and switch off electrics near the water.",
            _ => null
        };
        var reason = best.Score == 0
            ? "No clear category keywords found."
            : $"Matched {best.Score} {Application.Common.Display.Label(category).ToLowerInvariant()} keyword{(best.Score == 1 ? "" : "s")}" +
              (emergency is not null ? $"; \"{emergency}\" indicates an emergency." : high is not null ? $"; \"{high}\" suggests high priority." : ".");
        return new TriageSuggestionDto(category, priority, Math.Round(confidence, 2), reason, safety);
    }
}

/// <summary>
/// Demo assistant: retrieval over approved documents + extractive answer. No LLM is called.
/// The production implementation is SemanticKernelAIService (RentCare.Infrastructure.Server).
/// </summary>
public sealed class RetrievalOnlyAIService(IKnowledgeRetriever retriever, ICurrentUserContext current, IMaintenanceRequestService requests) : IAIService
{
    public string Mode => "Demo retrieval · no LLM connected";

    public async Task<AiAnswerDto> AskAsync(AiChatRequest request, CancellationToken ct = default)
    {
        var role = current.User?.Role ?? UserRole.Tenant;
        var chunks = await retriever.SearchAsync(request.Question, role, 3, ct);
        await Task.Delay(350, ct);
        if (chunks.Count == 0)
        {
            return new AiAnswerDto(
                "I couldn't find this in the approved RentCare documents. Please contact your property manager, or report it as a maintenance request so the team can help.",
                [], Mode, ["How do I report a repair?", "What counts as an emergency?"]);
        }

        var sb = new StringBuilder("Here's what the approved documents say:\n\n");
        foreach (var c in chunks.Take(2))
            sb.Append("• ").Append(FirstSentences(c.Text, 3)).Append(" [").Append(c.DocumentTitle).Append("]\n\n");
        if (role == UserRole.Tenant) sb.Append("If the issue still needs attention, report it from Maintenance → Report an issue.");

        var followUps = chunks[0].DocumentTitle switch
        {
            var t when t.Contains("Heating") => new[] { "How do I top up boiler pressure?", "Why is my radiator cold?" },
            var t when t.Contains("Emergency") => ["What should I do if I smell gas?", "How fast are emergencies handled?"],
            var t when t.Contains("Pest") => ["How do I prepare for a pest treatment?"],
            var t when t.Contains("Damp") => ["When should I report mould?"],
            _ => ["What are the response times?", "What am I responsible for as a tenant?"]
        };
        return new AiAnswerDto(sb.ToString().Trim(), chunks.Select(c => new AiSourceDto(c.DocumentId, c.DocumentTitle, Truncate(c.Text, 220), c.Score)).ToList(), Mode, followUps);
    }

    public Task<TriageSuggestionDto> SuggestTriageAsync(string title, string description, CancellationToken ct = default) =>
        Task.FromResult(TriageRules.Suggest(title, description));

    public async Task<string> SummariseRequestAsync(Guid requestId, CancellationToken ct = default)
    {
        var r = await requests.GetByIdAsync(requestId, ct);
        var days = (DateTimeOffset.UtcNow - r.Summary.CreatedAt).TotalDays;
        var sb = new StringBuilder();
        sb.Append($"{r.Summary.ReferenceNumber} is a {r.Summary.Priority.ToString().ToLowerInvariant()} priority {Application.Common.Display.Label(r.Summary.Category).ToLowerInvariant()} request ");
        sb.Append($"for {r.Summary.PropertyName} {r.Summary.UnitNumber}, opened {(days < 1 ? "today" : $"{days:0} day(s) ago")}. ");
        sb.Append($"Current status: {Application.Common.Display.Label(r.Status)}. ");
        if (r.WorkOrder is { } wo) sb.Append($"Assigned to {wo.WorkerName}" + (wo.ScheduledFor is { } s ? $", visit {s.LocalDateTime:ddd d MMM HH:mm}. " : ". "));
        if (r.Timeline.Any(t => t.Status == Domain.Enums.RequestStatus.Reopened)) sb.Append("It has been reopened at least once. ");
        if (r.WorkOrder?.CompletionSummary is { } cs) sb.Append($"Work summary: {cs}");
        return sb.ToString().Trim();
    }

    private static string FirstSentences(string text, int n)
    {
        var withoutHeading = Regex.Replace(text, @"^Section \d+ – [^.]+\.\s*", "");
        var sentences = Regex.Split(withoutHeading, @"(?<=[.!?])\s+");
        return string.Join(" ", sentences.Take(n));
    }

    private static string Truncate(string s, int len) => s.Length <= len ? s : s[..(len - 1)] + "…";
}
