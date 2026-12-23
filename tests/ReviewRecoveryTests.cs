using System.IO;
using System.Text.RegularExpressions;
using MyMuse;

partial class Program
{
    static async Task CheckReviewRecovery(CodeIndex code, Options options, ScreenImage image)
    {
        var progress = new List<string>();
        Task<AnalysisPlan> Build(ReviewModel model, CancellationToken ct = default) =>
            AnalysisPlan.Build(model, options, "review", code, [image], [], true, true, progress.Add, ct);

        foreach (var (failure, state, reason) in new[]
        {
            ("discard [1]", TurnState.Complete, "인용 범위 오류"), // Image 1 is only visible in the final call.
            ("discard", TurnState.Complete, "인용 누락"),
            ("", TurnState.Complete, "빈 응답"),
            ("discard", TurnState.Truncated, "출력 한도 초과"),
            ("discard", TurnState.Interrupted, "응답 중단")
        })
        {
            progress.Clear();
            var model = new ReviewModel((call, id) => call == 2
                ? (failure + (state == TurnState.Complete ? "" : id), state)
                : ("ok " + id, TurnState.Complete));
            var plan = await Build(model);
            Assert(model.Batches[1] == model.Batches[2] && model.Batches.Count(b => b == model.Batches[0]) == 1 &&
                model.Limits[2] > model.Limits[1] && model.Batches.Last().Contains("fn_599") &&
                progress.Any(p => p.Contains(reason)) && plan.Coverage.Contains("재시도 1회") &&
                !plan.Prompt.Last().content.Contains("discard") && plan.Images.Single() == image.DataUrl &&
                plan.Evidence.Validate("결론 [1] [2]", TurnState.Complete).State == TurnState.Complete,
                "isolated section retry after " + reason);
            Assert(plan.Evidence.Validate("결론 [2] [3]", TurnState.Complete).State == TurnState.InvalidReference &&
                plan.Evidence.Cited.SetEquals([2]), "hidden original IDs cannot be cited after compression");
        }

        var repeated = new ReviewModel((call, id) => call is 2 or 3 ? ("discard [999999]", TurnState.Complete) : ("ok " + id, TurnState.Complete));
        var partial = await Build(repeated);
        string sourceId = Regex.Match(repeated.Batches[1], @"\[\d+\]").Value;
        Assert(partial.Coverage.Contains("부분 검토") && partial.ResultNote.Contains("인용 범위 오류") && partial.ResultNote.Contains("long.py") &&
            partial.Prompt.Last().content.Contains(sourceId + " long.py") && !partial.Prompt.Last().content.Contains("discard") &&
            partial.Prompt[0].content.Contains("부분 검토") && repeated.Batches.Last().Contains("fn_599"),
            "persistent error discards model output, quotes original source and continues");
        var answer = partial.Evidence.Validate("근거 [1] " + sourceId + "\n~~~cpp\nbroken();\n~~~", TurnState.Complete, "analysis", partial.ResultNote);
        Assert(answer.State == TurnState.PartialReview && Conversation.Display(answer).Contains("부분 검토") &&
            Conversation.Draft(answer) == null && partial.Evidence.Validate("결론 [999999]", TurnState.Complete).State == TurnState.InvalidReference,
            "partial review remains readable with edits disabled and citations enforced");

        var broken = new ReviewModel((_, _) => ("discard", TurnState.Truncated));
        var excerpts = await Build(broken);
        Assert(excerpts.Coverage.Contains("부분 검토") && !excerpts.Prompt.Last().content.Contains("discard") &&
            excerpts.Prompt.Last().content.Contains("fn_599") && broken.Batches.Count <= code.Blocks.Count,
            "multi-stage failures converge to bounded source excerpts");

        var small = new SectionReview(broken, 8192, "review", excerpts.Evidence.Sources.Skip(1).Take(6).ToList(), 1, _ => { }, default);
        var limited = await small.Prepare(body => [new("user", body)], turns => Task.FromResult(turns[0].content.Length < 350), 350);
        Assert(small.Partial && small.VisibleIds.SequenceEqual([1, 2]) && limited.Single().content.Contains("[2] long.py"),
            "tight final context keeps only the image and actual visible excerpt IDs");

        using var stop = new CancellationTokenSource();
        var cancelled = new ReviewModel((_, _) => { stop.Cancel(); return ("", TurnState.Truncated); });
        try { await Build(cancelled, stop.Token); throw new Exception("review cancellation ignored"); }
        catch (OperationCanceledException) { Assert(cancelled.Batches.Count == 1, "cancelled review never retries"); }

        var disconnected = new ReviewModel((_, _) => throw new IOException("offline"));
        try { await Build(disconnected); throw new Exception("engine failure ignored"); }
        catch (IOException ex) when (ex.Message == "offline") { Assert(disconnected.Batches.Count == 1, "engine failures do not masquerade as citation failures"); }
    }
}
