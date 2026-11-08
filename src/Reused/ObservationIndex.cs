using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Newtonsoft.Json.Linq;

namespace APIbridge
{
    // Pure reference identities and read validity. Never use names, Unity instance IDs or save IDs as identity.
    internal sealed class ObservationIndex
    {
        private sealed class ReferenceComparer : IEqualityComparer<object>
        {
            public new bool Equals(object a, object b) { return ReferenceEquals(a, b); }
            public int GetHashCode(object value) { return RuntimeHelpers.GetHashCode(value); }
        }
        private sealed class Entry
        {
            public string Id, Stamp;
            public int Version, Seen;
            public long ReadAt;
            public bool Current;
        }
        private readonly Dictionary<object, Entry> refs = new Dictionary<object, Entry>(new ReferenceComparer());
        private readonly Dictionary<string, Entry> ids = new Dictionary<string, Entry>();
        internal readonly string Scope = Guid.NewGuid().ToString("N");
        private int frame, serial;
        internal void Begin() { frame++; }
        internal string Identity(object value, string kind)
        {
            if (value == null) return null;
            Entry entry;
            if (!refs.TryGetValue(value, out entry))
            {
                // Fail explicitly rather than silently reassigning a live identity.
                if (refs.Count >= 16384) throw new InvalidOperationException("observation_identity_limit");
                entry = new Entry { Id = kind + ":" + Scope + ":" + (++serial) };
                refs.Add(value, entry); ids.Add(entry.Id, entry);
            }
            return entry.Id;
        }
        internal JObject Observe(string id, string stamp)
        {
            var entry = ids[id];
            if (!entry.Current || entry.Stamp != stamp)
            { entry.Version++; entry.ReadAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
            entry.Stamp = stamp; entry.Seen = frame; entry.Current = true;
            return new JObject { ["token"] = id + "@" + entry.Version, ["version"] = entry.Version,
                ["read_at"] = entry.ReadAt, ["valid"] = true };
        }
        internal void End()
        {
            foreach (var entry in ids.Values) if (entry.Seen != frame) entry.Current = false;
        }
        internal bool IsCurrent(string token)
        {
            if (token == null) return false;
            int split = token.LastIndexOf('@'); Entry entry;
            return split > 0 && ids.TryGetValue(token.Substring(0, split), out entry) && entry.Current &&
                token == entry.Id + "@" + entry.Version;
        }
    }
}
