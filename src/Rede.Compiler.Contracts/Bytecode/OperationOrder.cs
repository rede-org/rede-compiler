using System.Security.Cryptography;
using System.Text;

namespace Rede.Compiler.Contracts.Bytecode;

/// <summary>
/// The order the compiler gives a module's operations: by the SHA-256 hash of the symbol id's UTF-8 bytes, compared
/// byte by byte.
/// </summary>
/// <remarks>
/// The language leaves the order of operations that occur for the same reason unspecified (S-ORD-1). A hash gives the
/// same order for the same ids every time, wherever the operations are declared, and can't practically be steered by
/// choosing names. Runtimes follow the module's order and don't need to compute this.
/// </remarks>
public static class OperationOrder
{
    /// <summary>Sorts items by the hash of their operation's symbol id.</summary>
    public static IReadOnlyList<T> Sort<T>(IEnumerable<T> items, Func<T, string> symbolId) =>
        // Uppercase hexadecimal compares ordinally exactly as the bytes do.
        [.. items.OrderBy(item => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(symbolId(item)))), StringComparer.Ordinal)];
}
