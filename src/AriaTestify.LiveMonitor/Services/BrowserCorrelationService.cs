using System.Text.RegularExpressions;
using AriaTestify.Core.Models;

namespace AriaTestify.LiveMonitor.Services;

public sealed class BrowserCorrelationService
{
    private static readonly TimeSpan StandardCorrelationWait = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan MissingTextCorrelationWait = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan CorrelationPollInterval = TimeSpan.FromMilliseconds(100);
    private readonly object _gate = new();
    private readonly List<BrowserObservation> _observations = [];

    public event EventHandler? CompanionActivity;

    public void Add(BrowserObservation observation)
    {
        lock (_gate)
        {
            _observations.Add(observation);
            PruneLocked(DateTimeOffset.UtcNow);
        }

        CompanionActivity?.Invoke(this, EventArgs.Empty);
    }

    public async Task EnrichAsync(AnnouncementRecord record, CancellationToken cancellationToken = default)
    {
        var wait = IsMissingLiveRegionText(record)
            ? MissingTextCorrelationWait
            : StandardCorrelationWait;
        var deadline = DateTimeOffset.UtcNow + wait;

        do
        {
            await Task.Delay(CorrelationPollInterval, cancellationToken).ConfigureAwait(false);
            BrowserObservation? match;
            lock (_gate)
            {
                PruneLocked(DateTimeOffset.UtcNow);
                match = FindBestMatchLocked(record);
                if (match is not null)
                {
                    _observations.Remove(match);
                }
            }

            if (match is not null)
            {
                Apply(record, match);
                return;
            }
        }
        while (DateTimeOffset.UtcNow < deadline);
    }

    private BrowserObservation? FindBestMatchLocked(AnnouncementRecord record)
    {
        var recordUtc = record.Timestamp.ToUniversalTime();
        return _observations
            .Select(item => new
            {
                Item = item,
                Delta = Math.Abs((item.Timestamp.ToUniversalTime() - recordUtc).TotalMilliseconds),
                Score = Score(record, item)
            })
            .Where(candidate => candidate.Delta <= 5000 && candidate.Score >= 35)
            .OrderByDescending(candidate => candidate.Score)
            .ThenBy(candidate => candidate.Delta)
            .Select(candidate => candidate.Item)
            .FirstOrDefault();
    }

    private static int Score(AnnouncementRecord record, BrowserObservation observation)
    {
        var score = 0;
        var notificationEvent = record.EventName.Contains("Notification", StringComparison.OrdinalIgnoreCase);
        if (notificationEvent && observation.Type == "ariaNotify") score += 35;
        if (!notificationEvent && observation.Type == "live-region") score += 35;

        var missingUiaText = IsMissingUiaText(record);
        var message = missingUiaText ? "" : Normalize(record.Message);
        var observed = Normalize(observation.Message);
        var region = Normalize(observation.RegionText);

        if (missingUiaText && observation.Type == "live-region" &&
            (observed.Length > 0 || region.Length > 0))
        {
            score += 30;
        }

        var automationId = NormalizeIdentifier(record.SourceAutomationId);
        var domId = ExtractDomId(observation);
        if (automationId.Length > 0 && domId.Length > 0 &&
            string.Equals(automationId, domId, StringComparison.OrdinalIgnoreCase))
        {
            score += 45;
        }

        var sourceName = Normalize(record.SourceName);
        if (sourceName.Length > 0 && region.Length > 0)
        {
            if (sourceName == region) score += 30;
            else if (sourceName.Contains(region, StringComparison.Ordinal) || region.Contains(sourceName, StringComparison.Ordinal)) score += 20;
        }

        if (message.Length > 0 && observed.Length > 0)
        {
            if (message == observed) score += 70;
            else if (message.Contains(observed, StringComparison.Ordinal) || observed.Contains(message, StringComparison.Ordinal)) score += 50;
            else score += (int)(TokenSimilarity(message, observed) * 45);
        }

        if (message.Length > 0 && region.Length > 0)
        {
            if (message == region) score += 40;
            else if (message.Contains(region, StringComparison.Ordinal) || region.Contains(message, StringComparison.Ordinal)) score += 30;
            else score += (int)(TokenSimilarity(message, region) * 25);
        }

        return score;
    }

    private static double TokenSimilarity(string first, string second)
    {
        var a = first.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var b = second.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        if (a.Count == 0 || b.Count == 0) return 0;
        var intersection = a.Intersect(b).Count();
        var union = a.Union(b).Count();
        return union == 0 ? 0 : (double)intersection / union;
    }

    private static void Apply(AnnouncementRecord record, BrowserObservation observation)
    {
        record.BrowserEnriched = true;
        var usedDomMessageFallback = false;
        var usedWholeRegionFallback = false;

        if (observation.Type == "live-region" && IsMissingUiaText(record))
        {
            var changedText = CleanDisplayText(observation.Message);
            var wholeRegionText = CleanDisplayText(observation.RegionText);
            var replacement = changedText;

            if (replacement.Length == 0)
            {
                replacement = wholeRegionText;
                usedWholeRegionFallback = replacement.Length > 0;
            }

            if (replacement.Length > 0)
            {
                record.Message = replacement;
                record.MessageSource = usedWholeRegionFallback
                    ? "Current live-region DOM text (browser companion)"
                    : "Added or updated DOM text (browser companion)";
                usedDomMessageFallback = true;
            }
        }
        record.Method = observation.MethodLabel.Length > 0
            ? observation.MethodLabel
            : observation.Type == "ariaNotify" ? "ariaNotify" : "ARIA live region";
        if (observation.Politeness.Length > 0)
        {
            record.Priority = ToTitleCase(observation.Politeness);
        }

        record.SourceDom = observation.SourceHtml;
        record.SourceSelector = observation.SourceSelector;
        record.Url = observation.Url;
        record.DocumentTitle = observation.Title;
        record.BrowserOptions = observation.OptionsJson;

        if (observation.TriggerEvent.Length > 0)
        {
            record.TriggerEvent = observation.TriggerEvent;
            record.TriggerElement = Join(observation.TriggerSelector, observation.TriggerHtml);
            record.TriggerConfidence = observation.TriggerConfidence.Length > 0
                ? observation.TriggerConfidence
                : "Most recent page event captured before the accessibility event";
        }
        else if (record.TriggerEvent.Length == 0)
        {
            record.TriggerConfidence = "No recent user event was observed";
        }

        record.Notes = observation.Type == "ariaNotify"
            ? "The browser companion intercepted the page's ariaNotify call and correlated it with the UI Automation event."
            : usedDomMessageFallback
                ? usedWholeRegionFallback
                    ? "Windows UI Automation raised the live-region event but exposed no message text. The displayed message is the current live-region DOM text supplied by the correlated browser observation."
                    : "Windows UI Automation raised the live-region event but exposed no message text. The displayed message is the text added or updated by the correlated DOM mutation observed by the browser companion."
                : "The browser companion identified the live-region semantics and correlated the DOM mutation with the UI Automation event.";
    }

    private static bool IsMissingLiveRegionText(AnnouncementRecord record) =>
        record.EventName.Contains("LiveRegion", StringComparison.OrdinalIgnoreCase) &&
        IsMissingUiaText(record);

    private static bool IsMissingUiaText(AnnouncementRecord record) =>
        string.IsNullOrWhiteSpace(record.Message) ||
        string.Equals(
            record.Message.Trim(),
            AnnouncementRecord.MissingUiaTextPlaceholder,
            StringComparison.Ordinal);

    private static string CleanDisplayText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        return Regex.Replace(value, @"\s+", " ").Trim();
    }

    private static string ExtractDomId(BrowserObservation observation)
    {
        var selector = observation.SourceSelector.Trim();
        var selectorMatch = Regex.Match(selector, @"^#(?<id>[A-Za-z0-9_-]+)$");
        if (selectorMatch.Success)
        {
            return selectorMatch.Groups["id"].Value;
        }

        var htmlMatch = Regex.Match(
            observation.SourceHtml,
            "\\bid\\s*=\\s*[\"'](?<id>[^\"']+)[\"']",
            RegexOptions.IgnoreCase);
        return htmlMatch.Success ? htmlMatch.Groups["id"].Value : "";
    }

    private static string NormalizeIdentifier(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "" : value.Trim();

    private void PruneLocked(DateTimeOffset now)
    {
        _observations.RemoveAll(item => now - item.Timestamp.ToUniversalTime() > TimeSpan.FromSeconds(20));
    }

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        value = Regex.Replace(value.ToLowerInvariant(), @"\s+", " ").Trim();
        return Regex.Replace(value, @"[^\p{L}\p{N}\s%.,:;!?+-]", "");
    }

    private static string ToTitleCase(string value) => value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..];

    private static string Join(params string[] values) => string.Join(" | ", values.Where(value => !string.IsNullOrWhiteSpace(value)));
}
