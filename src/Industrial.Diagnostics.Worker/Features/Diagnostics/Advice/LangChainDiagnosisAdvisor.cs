using System.Globalization;
using System.Net.Http.Json;
using System.Text;

namespace Industrial.Diagnostics.Worker.Features.Diagnostics.Advice;

/// <summary>
/// Asks the diagnosis-advisor service (<c>src/diagnosis-advisor</c>, Python and LangChain). The
/// service returns a structured answer and refuses one that cites numbers the evidence lacks, so
/// anything but a complete answer throws here and the caller writes the offline text.
/// </summary>
public sealed class LangChainDiagnosisAdvisor(HttpClient http) : IDiagnosisAdvisor
{
    internal const int StepCount = 3;

    public string Name => "langchain";

    public async Task<string> DiagnoseAsync(
        DiagnosisEvidence evidence,
        CancellationToken cancellationToken
    )
    {
        var analysis = RuleBasedDiagnosisAdvisor.Analyze(evidence);
        using var response = await http.PostAsJsonAsync(
            "diagnose",
            BuildRequest(evidence, analysis),
            cancellationToken
        );
        response.EnsureSuccessStatusCode();

        var answer = await response.Content.ReadFromJsonAsync<Answer>(cancellationToken);
        if (
            answer is not { Evidence.Count: > 0, Steps.Count: StepCount }
            || answer.Confidence is not ("low" or "medium" or "high")
            || string.IsNullOrWhiteSpace(answer.Cause)
            || answer.Evidence.Any(string.IsNullOrWhiteSpace)
            || answer.Steps.Any(string.IsNullOrWhiteSpace)
        )
        {
            throw new InvalidOperationException("The diagnosis service returned an incomplete answer.");
        }
        return Format(RuleBasedDiagnosisAdvisor.Finding(evidence, analysis), answer);
    }

    internal static Request BuildRequest(DiagnosisEvidence evidence, DiagnosisAnalysis analysis) =>
        new(
            evidence.EquipmentId,
            evidence.EngineTemperature,
            evidence.OilPressure,
            analysis.Pattern == DiagnosisPattern.SensorFault ? null : evidence.DetectorPValue,
            analysis.Pattern.ToString(),
            analysis.BaselineMedian,
            analysis.RobustZ,
            evidence.Recent,
            evidence.Fleet,
            evidence.AnomaliesLast24Hours
        );

    private static string Format(string finding, Answer answer)
    {
        var text = new StringBuilder("[AI diagnosis] ").Append(finding);
        text.Append(
            CultureInfo.InvariantCulture,
            $" Likely cause ({answer.Confidence} confidence): {Sentence(answer.Cause)} Evidence:"
        );
        foreach (var fact in answer.Evidence)
            text.Append(' ').Append(Sentence(fact));
        for (var i = 0; i < answer.Steps.Count; i++)
            text.Append(CultureInfo.InvariantCulture, $" {i + 1}. {Sentence(answer.Steps[i])}");
        return text.ToString();
    }

    private static string Sentence(string text) => text.Trim().TrimEnd('.') + ".";

    internal sealed record Request(
        string EquipmentId,
        double EngineTemperature,
        double? OilPressure,
        double? DetectorPValue,
        string Pattern,
        double? BaselineMedian,
        double? RobustZ,
        IReadOnlyList<ContextReading> Recent,
        IReadOnlyList<ContextReading> Fleet,
        int AnomaliesLast24Hours
    );

    internal sealed record Answer(
        string Confidence,
        string Cause,
        IReadOnlyList<string> Evidence,
        IReadOnlyList<string> Steps
    );
}
