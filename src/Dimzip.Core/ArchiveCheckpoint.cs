using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Dimzip.Core.Tests")]

namespace Dimzip.Core;

// Internal fault checkpoints exercise failures at irreversible I/O boundaries.
internal enum ArchiveCheckpoint
{
    AfterArchiveWrite,
    BeforeArchivePublish,
    BeforeExtractMove,
    AfterExtractMove
}
