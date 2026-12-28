using UnityEngine;

/// <summary>Credit Card: el primer objeto de la tienda que un jugador compre este turno cuesta 0¢.</summary>
[CreateAssetMenu(fileName = "CreditCardEffect", menuName = "Four Souls/Effects/Credit Card - Free Shop Item")]
public class CreditCardEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        gameManager.SetCreditCard(true);
    }

    public override string GetDescription() => "El primer objeto de la tienda que un jugador compre este turno cuesta 0¢";
}
