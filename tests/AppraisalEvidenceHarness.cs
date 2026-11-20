using System;
using System.Linq;
using APIbridge;

internal static class AppraisalEvidenceHarness
{
    private static int assertions;
    private static void Check(bool value) { assertions++; if (!value) throw new Exception("appraisal evidence assertion " + assertions); }
    public static void Main()
    {
        Check(AppraisalEvidence.Decide(true, true, 36, false, true, false) == "accepted");
        Check(AppraisalEvidence.Decide(true, false, 0, true, true, true) == "native_refused");
        Check(AppraisalEvidence.Decide(true, false, 0, true, true, false) == null);
        Check(AppraisalEvidence.Decide(false, true, 36, false, true, true) == null);
        Check(AppraisalEvidence.Decide(true, true, 0, false, true, true) == null);
        Check(AppraisalEvidence.Decide(true, false, 36, true, true, true) == null);
        Check(AppraisalEvidence.Decide(true, false, 0, false, true, true) == null);
        Check(AppraisalEvidence.Decide(true, false, 0, true, false, true) == null);
        Check(AppraisalEvidence.NewDisplayedLines(new[] { "intro" }, new[] { "intro", "too low" }).SequenceEqual(new[] { "too low" }));
        Check(AppraisalEvidence.NewDisplayedLines(new[] { "a", "b", "c" }, new[] { "b", "c", "c" }).SequenceEqual(new[] { "c" }));
        Check(AppraisalEvidence.NewDisplayedLines(new[] { "a", "b" }, new[] { "a", "b" }).Length == 0);
        Check(AppraisalEvidence.NewDisplayedLines(Array.Empty<string>(), new[] { "response" }).Length == 1);
        Console.WriteLine("PASS " + assertions + " appraisal evidence assertions");
    }
}
