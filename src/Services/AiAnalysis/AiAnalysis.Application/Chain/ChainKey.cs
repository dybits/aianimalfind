using System.Security.Cryptography;
using System.Text;

namespace AiAnalysis.Application.Chain;

/// <summary>
/// The cache key of a step (BR-13): SHA-256 over the ids of the <b>included</b> photos before it (in order), the prompt version and the
/// model. A step for the same photo with the same key is reused without a model call; removing an earlier photo changes the keys of
/// the later photos only when the removed photo was included.
/// </summary>
public static class ChainKey
{
    public static byte[] Compute(IReadOnlyList<Guid> includedPrecedingPhotoIds, string promptVersion, string modelId)
    {
        ArgumentNullException.ThrowIfNull(includedPrecedingPhotoIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(promptVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);

        var builder = new StringBuilder();
        foreach (var id in includedPrecedingPhotoIds)
        {
            builder.Append(id.ToString("N")).Append(':');
        }

        builder.Append('|').Append(promptVersion).Append('|').Append(modelId);
        return SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
    }
}
