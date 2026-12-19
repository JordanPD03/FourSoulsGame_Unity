using UnityEngine;

/// <summary>The Sun: pon esto en el fondo del mazo de Loot; si lo haces y es tu turno, tienes un turno extra después de este.</summary>
[CreateAssetMenu(fileName = "SunEffect", menuName = "Four Souls/Effects/Tarot - The Sun")]
public class SunEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || player == null) return;
        gameManager.SunToBottomAndExtraTurn(player, card);
    }

    public override string GetDescription() => "Al fondo del mazo de Loot: turno extra si es tu turno";
}
