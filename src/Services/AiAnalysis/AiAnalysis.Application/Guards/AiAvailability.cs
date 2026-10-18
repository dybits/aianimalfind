using AiAnalysis.Application.Observability;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AiAnalysis.Application.Guards;

/// <summary>Why the model cannot be called right now.</summary>
public enum AiAvailabilityState
{
    /// <summary>Calls are allowed.</summary>
    Available,

    /// <summary>The kill switch (<c>Ai:Enabled</c>) is off.</summary>
    Disabled,

    /// <summary>The key in Key Vault is empty or still the placeholder <c>UNSET</c>.</summary>
    KeyMissing,

    /// <summary>The provider rejected the key (401/403); stays so for the lifetime of the instance.</summary>
    KeyInvalid,
}

/// <summary>
/// Decides whether the model may be called at all (US-7): the kill switch, the key placeholder and a rejected key. Singleton: the
/// "key missing" warning is logged once per instance lifetime, and a rejected key stays rejected until the host restarts.
/// </summary>
public sealed class AiAvailability(IOptions<AiOptions> ai, IOptions<AnthropicKeyOptions> key, ILogger<AiAvailability> logger)
{
    private int _keyMissingLogged;
    private int _killSwitchLogged;
    private volatile bool _keyInvalid;

    /// <summary>The current availability. Logs the reason once per instance.</summary>
    public AiAvailabilityState Current
    {
        get
        {
            if (!ai.Value.Enabled)
            {
                if (Interlocked.Exchange(ref _killSwitchLogged, 1) == 0)
                {
                    AiLog.KillSwitchOff(logger);
                }

                return AiAvailabilityState.Disabled;
            }

            if (key.Value.IsMissing)
            {
                if (Interlocked.Exchange(ref _keyMissingLogged, 1) == 0)
                {
                    AiLog.KeyMissing(logger);
                }

                return AiAvailabilityState.KeyMissing;
            }

            return _keyInvalid ? AiAvailabilityState.KeyInvalid : AiAvailabilityState.Available;
        }
    }

    /// <summary>The state from configuration only, without logging (used by the daily run to decide whether to open the database).</summary>
    public bool IsConfiguredOn => ai.Value.Enabled && !key.Value.IsMissing;

    /// <summary>Remembers that the provider rejected the key.</summary>
    public void MarkKeyInvalid(int statusCode)
    {
        if (!_keyInvalid)
        {
            _keyInvalid = true;
            AiLog.KeyRejected(logger, statusCode);
        }
    }
}
