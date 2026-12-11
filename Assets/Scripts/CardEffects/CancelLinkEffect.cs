using UnityEngine;

/// <summary>
/// Cancela un eslabón de la cadena elegido al jugar la carta (p.ej. "cancela la activación de un
/// objeto"). Solo puede apuntar a eslabones que aún no resolvieron y están POR DEBAJO de esta carta
/// en la pila. Los costos ya pagados no se devuelven.
/// </summary>
[CreateAssetMenu(fileName = "CancelLinkEffect", menuName = "Four Souls/Effects/Cancel Link")]
public class CancelLinkEffect : CardEffect
{
    [Header("Cancel Link Settings")]
    [Tooltip("Tipos de eslabón que se pueden cancelar (vacío = cualquiera)")]
    public ChainLinkKind[] allowedKinds = { ChainLinkKind.ItemAbility, ChainLinkKind.Loot };

    public override bool RequiresTarget => true;
    public override TargetType[] AllowedTargets => new[] { TargetType.ChainLink };

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || target == null || target.targetType != TargetType.ChainLink)
        {
            Debug.LogWarning("[CancelLinkEffect] Sin objetivo de eslabón.");
            return;
        }
        if (!gameManager.CancelChainLink(target.targetLinkId, allowedKinds))
        {
            Debug.Log("[CancelLinkEffect] El eslabón objetivo ya no se puede cancelar (ya resolvió o no es válido).");
        }
    }

    /// <summary>Solo se puede jugar si hay un eslabón pendiente de un tipo cancelable.</summary>
    public override bool CanPlayNow(GameManager gameManager)
    {
        return gameManager != null && gameManager.HasCancellableLink(allowedKinds);
    }

    public override string GetDescription() => "Cancela un eslabón de la cadena";
}
