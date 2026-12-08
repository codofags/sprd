using System;
using System.Collections.Generic;

namespace Ship.Model
{
    public enum DocumentHistoryErrorCode
    {
        None = 0,
        NullDocument,
        CommandFailed,
        NothingToUndo,
        NothingToRedo,
        RevisionOverflow
    }

    public sealed class DocumentHistoryResult
    {
        public bool Succeeded { get; }
        public ShipDocument Document { get; }
        public DocumentHistoryErrorCode ErrorCode { get; }
        public string Message { get; }

        private DocumentHistoryResult(bool succeeded, ShipDocument document,
            DocumentHistoryErrorCode errorCode, string message)
        {
            Succeeded = succeeded;
            Document = document;
            ErrorCode = errorCode;
            Message = message ?? string.Empty;
        }

        internal static DocumentHistoryResult Success(ShipDocument document) =>
            new DocumentHistoryResult(true, document, DocumentHistoryErrorCode.None, string.Empty);

        internal static DocumentHistoryResult Failure(DocumentHistoryErrorCode code, string message) =>
            new DocumentHistoryResult(false, null, code, message);
    }

    /// <summary>
    /// Bounded undo/redo history for immutable ShipDocument snapshots. Revisions are always monotonic:
    /// undo and redo restore document content but never roll the revision counter backwards.
    /// </summary>
    public sealed class DocumentHistory
    {
        private sealed class Entry
        {
            public readonly ShipDocument Before;
            public readonly ShipDocument After;
            public readonly string MergeKey;

            public Entry(ShipDocument before, ShipDocument after, string mergeKey)
            {
                Before = before;
                After = after;
                MergeKey = mergeKey;
            }
        }

        private readonly List<Entry> undo = new List<Entry>();
        private readonly List<Entry> redo = new List<Entry>();
        private readonly int capacity;

        public ShipDocument Current { get; private set; }
        public int UndoCount => undo.Count;
        public int RedoCount => redo.Count;
        public bool CanUndo => undo.Count > 0;
        public bool CanRedo => redo.Count > 0;
        public int Capacity => capacity;

        public DocumentHistory(ShipDocument initialDocument, int capacity = 128)
        {
            Current = initialDocument ?? throw new ArgumentNullException(nameof(initialDocument));
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            this.capacity = capacity;
        }

        /// <summary>
        /// Applies a ChangeSet and records it. Consecutive calls with the same non-empty mergeKey
        /// coalesce into one undo step; callers should use a stable key per active editor gesture.
        /// </summary>
        public DocumentHistoryResult Execute(ChangeSet changeSet, string mergeKey = null)
        {
            if (changeSet == null)
                return DocumentHistoryResult.Failure(DocumentHistoryErrorCode.CommandFailed, "ChangeSet is null.");

            DocumentCommandResult commandResult = changeSet.Apply(Current);
            if (!commandResult.Succeeded)
                return DocumentHistoryResult.Failure(DocumentHistoryErrorCode.CommandFailed,
                    commandResult.Error == null ? "ChangeSet failed." : commandResult.Error.ToString());

            ShipDocument before = Current;
            ShipDocument after = commandResult.Document;
            Current = after;
            redo.Clear();

            string normalizedKey = string.IsNullOrWhiteSpace(mergeKey) ? null : mergeKey;
            if (normalizedKey != null && undo.Count > 0 &&
                string.Equals(undo[undo.Count - 1].MergeKey, normalizedKey, StringComparison.Ordinal) &&
                ReferenceEquals(undo[undo.Count - 1].After, before))
            {
                Entry previous = undo[undo.Count - 1];
                undo[undo.Count - 1] = new Entry(previous.Before, after, normalizedKey);
            }
            else
            {
                undo.Add(new Entry(before, after, normalizedKey));
                TrimOldest(undo);
            }

            return DocumentHistoryResult.Success(Current);
        }

        public DocumentHistoryResult Undo()
        {
            if (undo.Count == 0)
                return DocumentHistoryResult.Failure(DocumentHistoryErrorCode.NothingToUndo, "There is no document change to undo.");
            if (!TryNextRevision(out long revision)) return RevisionFailure();

            int last = undo.Count - 1;
            Entry entry = undo[last];
            ShipDocument restored = entry.Before.WithRevision(revision);
            undo.RemoveAt(last);
            redo.Add(entry);
            Current = restored;
            return DocumentHistoryResult.Success(Current);
        }

        public DocumentHistoryResult Redo()
        {
            if (redo.Count == 0)
                return DocumentHistoryResult.Failure(DocumentHistoryErrorCode.NothingToRedo, "There is no document change to redo.");
            if (!TryNextRevision(out long revision)) return RevisionFailure();

            int last = redo.Count - 1;
            Entry entry = redo[last];
            ShipDocument restored = entry.After.WithRevision(revision);
            redo.RemoveAt(last);
            undo.Add(entry);
            TrimOldest(undo);
            Current = restored;
            return DocumentHistoryResult.Success(Current);
        }

        /// <summary>Clears both stacks while retaining the current immutable document.</summary>
        public void Clear()
        {
            undo.Clear();
            redo.Clear();
        }

        private bool TryNextRevision(out long revision)
        {
            revision = 0;
            if (Current.Revision == long.MaxValue) return false;
            revision = Current.Revision + 1;
            return true;
        }

        private static DocumentHistoryResult RevisionFailure() =>
            DocumentHistoryResult.Failure(DocumentHistoryErrorCode.RevisionOverflow,
                "Cannot undo or redo because the document revision reached Int64.MaxValue.");

        private void TrimOldest(List<Entry> entries)
        {
            while (entries.Count > capacity) entries.RemoveAt(0);
        }
    }
}
