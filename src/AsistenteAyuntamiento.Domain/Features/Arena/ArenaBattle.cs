using System.ComponentModel.DataAnnotations;
using AsistenteAyuntamiento.Domain.Common.Enums;

namespace AsistenteAyuntamiento.Domain.Features.Arena;

public class ArenaBattle
{
    [Key]
    public long Id { get; set; }

    public Guid SessionId { get; set; } = Guid.NewGuid();

    /// <summary>Tenant (Auth0 Organization) of the user who started the battle.</summary>
    [Required]
    [MaxLength(50)]
    public string TenantId { get; set; } = string.Empty;

    /// <summary>Value of <see cref="UserId"/> once a battle has been anonymised.</summary>
    public const string AnonymousUserId = "anonymous";

    /// <summary>
    /// Auth0 <c>sub</c> of the user who started the battle. Only this user can vote on it. It is replaced by
    /// <see cref="AnonymousUserId"/> when the vote is cast (or, for a battle never voted, when it expires), because
    /// nothing downstream needs to know who voted what.
    /// </summary>
    [Required]
    [MaxLength(100)]
    public string UserId { get; set; } = string.Empty;

    [Required]
    public string UserQuery { get; set; } = string.Empty;

    public PipelineType LeftSystem { get; set; }

    public PipelineType RightSystem { get; set; }

    [Required]
    public string LeftResponse { get; set; } = string.Empty;

    [Required]
    public string RightResponse { get; set; } = string.Empty;

    public int LeftLatencyMs { get; set; }

    public int RightLatencyMs { get; set; }

    public int LeftTokens { get; set; }

    public int RightTokens { get; set; }

    public BattleWinner Winner { get; set; } = BattleWinner.Pending;

    public EvaluationPreference? ClarityReason { get; set; }

    public EvaluationPreference? PrecisionReason { get; set; }

    public string? OptionalComment { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>W3C trace id of the request that produced the answers, to find their LLM spans from a vote.</summary>
    [MaxLength(32)]
    public string? TraceId { get; set; }
}
