using UnityEngine;

/// <summary>
/// Pills! (1-2): "cancela la habilidad de un Loot siendo jugado". No se elige al jugar la carta: primero se resuelve su tirada
/// y, de vuelta en la cadena principal, quien tiró elige qué eslabón de Loot cancelar (como Butter Bean). La cadena espera.
/// </summary>
[CreateAssetMenu(fileName = "CancelLinkPromptEffect", menuName = "Four Souls/Effects/Cancel Link (elegir al resolver)")]
public class CancelLinkPromptEffect : CancelLinkEffect
{
    public override bool RequiresTarget => false;
    public override TargetType[] AllowedTargets => System.Array.Empty<TargetType>();

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginCancelLinkPick(player, card, allowedKinds);
    }

    [Tooltip("Solo se puede usar si YA hay un eslabón cancelable de esos tipos (IBS: no se paga por nada). Pills! lo deja en false: su tirada va primero")]
    public bool requireCancellableNow = false;
    public override bool CanPlayNow(GameManager gameManager) => !requireCancellableNow || (gameManager != null && gameManager.HasCancellableLink(allowedKinds));
    public override bool CanPlayNow(GameManager gameManager, PlayerData owner) => CanPlayNow(gameManager);

    public override string GetDescription() => "Cancela la habilidad de un Loot siendo jugado";
}
