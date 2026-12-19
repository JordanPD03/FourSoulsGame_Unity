using UnityEngine;

[CreateAssetMenu(fileName = "CompostEffect", menuName = "Four Souls/Effects/Compost - Loot From Discard")]
public class CompostEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        gameManager.ArmCompost(player);
    }

    public override string GetDescription() => "La próxima vez que un jugador fuera a lootear, lootea desde la cima del descarte de Loot";
}
