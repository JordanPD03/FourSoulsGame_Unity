using UnityEngine;

[CreateAssetMenu(fileName = "DamageMonsterChoiceEffect", menuName = "Four Souls/Effects/Damage A Monster (choose on board)")]
public class DamageMonsterChoiceEffect : CardEffect
{
    public int amount = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.DealDamageToMonsterChoice(player, amount);
    }

    public override string GetDescription() => $"Causa {amount} de daño a un monstruo";
}
