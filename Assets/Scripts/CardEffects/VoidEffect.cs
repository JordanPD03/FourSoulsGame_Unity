using UnityEngine;

/// <summary>Void: elige uno: descarta tu mano y lootea esa cantidad, o pon un monstruo que no esté siendo atacado o un objeto de la tienda en el descarte.</summary>
[CreateAssetMenu(fileName = "VoidEffect", menuName = "Four Souls/Effects/Void")]
public class VoidEffect : CardEffect
{
    public enum Mode { DiscardHandAndLoot = 0, DiscardMonsterOrShop = 1 }
    public Mode mode = Mode.DiscardHandAndLoot;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        if (mode == Mode.DiscardHandAndLoot) { if (player.hand.Count > 0) gameManager.DiscardHandAndLootAll(player.hand.Count, player); }
        else gameManager.BeginVoidDiscard(player);
    }

    public override bool CanPlayNow(GameManager gameManager, PlayerData owner)
    {
        if (gameManager == null) return true;
        return mode == Mode.DiscardHandAndLoot ? owner == null || owner.hand.Count > 0 : gameManager.HasVoidDiscardTarget();
    }

    public override string GetDescription() => mode == Mode.DiscardHandAndLoot ? "Descarta tu mano y lootea esa cantidad"
        : "Pon un monstruo que no esté siendo atacado o un objeto de la tienda en el descarte";
}
