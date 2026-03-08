using System.Buffers;
using System.Security.Cryptography;

public class Hashing
{
    // 1 MB read buffer — optimal for sequential SSD/NVMe reads
    private const int ReadBufferSize = 1 << 20; // 1 MB

    /// <summary>
    /// Fast SHA-256 only — no block hashes. Uses 1MB pooled buffer.
    /// </summary>
    public async Task<string> Sha256Async(string path, CancellationToken ct)
    {
        using var sha = SHA256.Create();
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.Read, ReadBufferSize, FileOptions.SequentialScan | FileOptions.Asynchronous);

        var buffer = ArrayPool<byte>.Shared.Rent(ReadBufferSize);
        try
        {
            int read;
            while ((read = await fs.ReadAsync(buffer.AsMemory(0, ReadBufferSize), ct)) > 0)
                sha.TransformBlock(buffer, 0, read, null, 0);

            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return Convert.ToHexString(sha.Hash!);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// SINGLE-PASS: Computes SHA-256 and 1MB block hashes in ONE sequential read.
    /// Eliminates the old pattern of reading the file twice.
    /// </summary>
    public async Task<(string Sha256, List<(int idx, string hash)> Blocks)> Sha256AndBlocksAsync(
        string path, CancellationToken ct)
    {
        using var fileSha = SHA256.Create();
        using var blockSha = SHA256.Create();

        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.Read, ReadBufferSize, FileOptions.SequentialScan | FileOptions.Asynchronous);

        var buffer = ArrayPool<byte>.Shared.Rent(ReadBufferSize);
        var blocks = new List<(int, string)>();
        int blockIndex = 0;
        int blockFilled = 0; // how many bytes accumulated in current block

        try
        {
            int read;
            while ((read = await fs.ReadAsync(buffer.AsMemory(blockFilled, ReadBufferSize - blockFilled), ct)) > 0)
            {
                // Feed to whole-file SHA256
                fileSha.TransformBlock(buffer, blockFilled, read, null, 0);

                blockFilled += read;

                // When we've accumulated a full 1MB block, hash it
                if (blockFilled >= ReadBufferSize)
                {
                    var blockHash = Convert.ToHexString(blockSha.ComputeHash(buffer, 0, blockFilled));
                    blocks.Add((blockIndex++, blockHash));
                    blockFilled = 0;
                }
            }

            // Hash any remaining partial block
            if (blockFilled > 0)
            {
                var blockHash = Convert.ToHexString(blockSha.ComputeHash(buffer, 0, blockFilled));
                blocks.Add((blockIndex, blockHash));
            }

            fileSha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return (Convert.ToHexString(fileSha.Hash!), blocks);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Block hashes only — kept for backward compatibility.</summary>
    public async Task<List<(int idx, string hash)>> BlockHashesAsync(
        string path, int blockSize, CancellationToken ct)
    {
        var list = new List<(int, string)>();
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.Read, ReadBufferSize, FileOptions.SequentialScan | FileOptions.Asynchronous);

        var buff = ArrayPool<byte>.Shared.Rent(blockSize);
        try
        {
            int read, i = 0;
            using var sha = SHA256.Create();

            while ((read = await fs.ReadAsync(buff.AsMemory(0, blockSize), ct)) > 0)
            {
                var h = Convert.ToHexString(sha.ComputeHash(buff, 0, read));
                list.Add((i++, h));
            }
            return list;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buff);
        }
    }
}
