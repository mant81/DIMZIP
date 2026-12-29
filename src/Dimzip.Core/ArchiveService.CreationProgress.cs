namespace Dimzip.Core;

public sealed partial class ArchiveService
{
    private sealed class CreationProgressReporter(IProgress<ArchiveCreationProgress> progress)
    {
        private ArchiveOperationPhase phase;
        private string? item;
        private long completed;
        private long? total;
        private long bytes;
        private long completedBytes;
        private long? itemLength;
        private long lastReported;
        private int stageNumber;
        private bool hasBegun;
        private bool firstTransferReported;

        public void Begin(ArchiveOperationPhase newPhase, long? itemCount)
        {
            var nextVerificationPass = hasBegun && newPhase == phase && newPhase == ArchiveOperationPhase.Verifying &&
                (itemCount.HasValue && !total.HasValue || !itemCount.HasValue && (completed > 0 || item != null));
            var nextCompressionPass = hasBegun && newPhase == phase && newPhase == ArchiveOperationPhase.Compressing && itemCount.HasValue && !total.HasValue;
            if (!hasBegun || newPhase != phase || nextVerificationPass || nextCompressionPass) stageNumber++;
            hasBegun = true;
            phase = newPhase;
            total = itemCount;
            completed = 0;
            completedBytes = 0;
            item = null;
            itemLength = null;
            firstTransferReported = false;
            Report();
        }

        public void StartItem(string name, long? length)
        {
            if (itemLength.HasValue) completedBytes = checked(completedBytes + itemLength.Value);
            item = name;
            bytes = 0;
            itemLength = length;
            ReportIfDue();
        }

        public void Advance(int count)
        {
            bytes += count;
            ReportIfDue();
        }

        public void SetPosition(long position)
        {
            bytes = position;
            ReportIfDue();
        }

        public void FinishItem()
        {
            completed++;
            if (total.HasValue && completed == total) Report();
            else ReportIfDue();
        }

        public Stream Track(Stream source) => new ProgressReadStream(source, this);

        private void ReportIfDue()
        {
            if (!firstTransferReported && bytes >= 1024 * 1024)
            {
                firstTransferReported = true;
                Report();
            }
            else if (FrameworkIO.TickCount64() - lastReported >= 100) Report();
        }

        private void Report()
        {
            lastReported = FrameworkIO.TickCount64();
            progress.Report(new(phase, item, completed, total, itemLength.HasValue ? bytes : null, itemLength, completedBytes, stageNumber));
        }
    }

    // The caller owns the underlying stream and disposes it separately.
    private sealed class ProgressReadStream(Stream inner, CreationProgressReporter progress) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, count);
            if (inner.CanSeek) progress.SetPosition(inner.Position);
            else progress.Advance(read);
            return read;
        }
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void Flush() => inner.Flush();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
