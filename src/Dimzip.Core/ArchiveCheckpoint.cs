using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Dimzip.Core.Tests")]
[assembly: InternalsVisibleTo("Dimzip")]

namespace Dimzip.Core;

// Internal fault checkpoints exercise failures at irreversible I/O boundaries.
internal enum ArchiveCheckpoint
{
    AfterArchiveWrite,
    BeforeArchivePublish,
    AfterExtractWrite, BeforeExtractMove,
    AfterExtractMove
}
