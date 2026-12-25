using UnityEngine;

/// <summary>
/// Base de los efectos que modifican una TIRADA de dado de la cadena (eslabón Roll más cercano por
/// debajo del eslabón que se está resolviendo). Se usan desde habilidades con
/// ItemAbility.usableInResponse = true. Si el eslabón de la tirada ya no está (o este efecto fue
/// cancelado), no hacen nada.
/// </summary>
public abstract class RollModifierEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || gameManager.Chain.CurrentLink == null)
        {
            Debug.LogWarning($"[{GetType().Name}] No hay una cadena resolviéndose: no hay tirada que modificar.");
            return;
        }
        ApplyToRoll(gameManager);
    }

    protected abstract void ApplyToRoll(GameManager gameManager);

    /// <summary>
    /// Con varias tiradas pendientes en la cadena, al JUGARLO se elige directamente en la cadena a cuál afecta (como Butter Bean);
    /// el efecto se aplica a esa tirada al resolverse. Con una sola tirada no pide nada.
    /// </summary>
    public override bool RequiresTarget => GameManager.Instance != null && GameManager.Instance.HasSeveralRollsToTarget();
    public override TargetType[] AllowedTargets => new[] { TargetType.ChainLink };

    /// <summary>Solo tiene sentido si hay una tirada pendiente en la cadena que modificar.</summary>
    public override bool CanPlayNow(GameManager gameManager)
    {
        return gameManager != null && gameManager.Chain.FindRollLinkBelow(null) != null;
    }
}
