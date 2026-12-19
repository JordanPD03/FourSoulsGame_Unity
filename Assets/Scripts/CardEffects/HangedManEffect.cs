using UnityEngine;

/// <summary>The Hanged Man: mira la cima de cada mazo; puedes poner cualquiera en el fondo. Luego lootea N.</summary>
[CreateAssetMenu(fileName = "HangedManEffect", menuName = "Four Souls/Effects/Tarot - The Hanged Man")]
public class HangedManEffect : CardEffect
{
    public int lootAfter = 2;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || player == null) return;
        int n = lootAfter;
        gameManager.BeginHangedMan(player, () => gameManager.GiveLootCards(player, n));
    }

    public override string GetDescription() => $"Mira la cima de cada mazo (puedes ponerlas en el fondo), luego lootea {lootAfter}";
}
