using UnityEngine;

/// <summary>Goat Head: al final de tu turno, descarta cualquier número de cartas de Loot y lootea esa cantidad.</summary>
[CreateAssetMenu(fileName = "GoatHeadEffect", menuName = "Four Souls/Effects/Goat Head - Discard Then Loot Same")]
public class GoatHeadEffect : CardEffect
{
    public override bool CanTrigger(GameManager gameManager, PlayerData owner) => gameManager != null && gameManager.HasLootInHand(owner);

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginGoatHead(player);
    }

    public override string GetDescription() => "Descarta cartas de Loot y lootea esa cantidad";
}
