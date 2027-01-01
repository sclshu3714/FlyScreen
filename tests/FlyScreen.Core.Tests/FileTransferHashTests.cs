using FlyScreen.Services.Clipboard;
using Xunit;

namespace FlyScreen.Core.Tests;

public class FileTransferHashTests
{
    [Fact]
    public void ComputeFileSha256Hex_MatchesKnownEmptyAndChangesWithContent()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fly-hash-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var empty = Path.Combine(dir, "empty.bin");
            File.WriteAllBytes(empty, []);
            Assert.Equal(
                "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
                FileTransferService.ComputeFileSha256Hex(empty));

            var a = Path.Combine(dir, "a.bin");
            var b = Path.Combine(dir, "b.bin");
            File.WriteAllBytes(a, [1, 2, 3, 4]);
            File.WriteAllBytes(b, [1, 2, 3, 5]);
            Assert.NotEqual(
                FileTransferService.ComputeFileSha256Hex(a),
                FileTransferService.ComputeFileSha256Hex(b));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
        }
    }
}
