using UnityEngine;

/// <summary>Lord of the Pit: cancela un ataque (el combate en curso y sus tiradas de ataque pendientes); ese jugador puede atacar una vez adicional este turno.</summary>
[CreateAssetMenu(fileName = "CancelAttackEffect", menuName = "Four Souls/Effects/Cancel Attack (Lord of the Pit)")]
public class CancelAttackEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        gameManager.CancelCurrentAttack();
    }

    public override bool CanPlayNow(GameManager gameManager) => gameManager != null && gameManager.HasAttackToCancel();

    public override string GetDescription() => "Cancela un ataque; ese jugador puede atacar una vez adicional este turno";
}
