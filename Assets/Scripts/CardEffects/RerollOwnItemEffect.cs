using UnityEngine;

/// <summary>Un objeto no eterno del dueño (al azar) se destruye y se reemplaza con el tope del mazo de tesoros (I Am Error).</summary>
[CreateAssetMenu(fileName = "RerollOwnItemEffect", menuName = "Four Souls/Effects/Room - Reroll Own Item")]
public class RerollOwnItemEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.RerollRandomItem(player);
    }

    public override string GetDescription() => "Re-rolea un objeto";
}
