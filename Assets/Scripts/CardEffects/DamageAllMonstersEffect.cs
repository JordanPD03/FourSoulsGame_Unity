using UnityEngine;

/// <summary>The Tower (3-4): cada monstruo recibe N de daño.</summary>
[CreateAssetMenu(fileName = "DamageAllMonstersEffect", menuName = "Four Souls/Effects/Damage All Monsters")]
public class DamageAllMonstersEffect : CardEffect
{
    public int amount = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        gameManager.DamageAllMonsters(amount);
    }

    public override string GetDescription() => $"Cada monstruo recibe {amount} de daño";
}
