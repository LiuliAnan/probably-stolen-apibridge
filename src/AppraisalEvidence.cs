using System;
using System.Linq;

namespace APIbridge
{
    internal static class AppraisalEvidence
    {
        internal static string[] NewDisplayedLines(string[] before, string[] after)
        {
            // The native, player-readable dialogue history is a capped queue.
            // Preserve duplicate lines and account for its oldest entries being removed.
            for (int overlap = Math.Min(before.Length, after.Length); overlap >= 0; overlap--)
                if (before.Skip(before.Length - overlap).SequenceEqual(after.Take(overlap))) return after.Skip(overlap).ToArray();
            return Array.Empty<string>();
        }
        internal static string Decide(bool sameContext, bool destroyed, int cashDelta, bool targetUnchanged, bool inspectionClosed, bool displayedFeedback)
        {
            if (!sameContext) return null;
            if (destroyed && cashDelta > 0) return "accepted";
            if (!destroyed && cashDelta == 0 && targetUnchanged && inspectionClosed && displayedFeedback) return "native_refused";
            return null;
        }
    }
}
