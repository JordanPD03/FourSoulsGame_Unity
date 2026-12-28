using UnityEngine;

/// <summary>Tesoros del lote O: Game Breaking Bug!, Lard, Hourglass, Head of Krampus. (Head of the Keeper y Guppy's Eye van por código.)</summary>
[CreateAssetMenu(fileName = "TreasureOEffect", menuName = "Four Souls/Effects/Tesoros O")]
public class TreasureOEffect : CardEffect
{
    public enum Mode { GameBreakingBug = 0, LardDiscard = 1, Hourglass = 2, HeadOfKrampus = 3 }
    public Mode mode = Mode.GameBreakingBug;

    public override bool CanTriggerWith(GameManager gameManager, PlayerData owner, TriggerContext ctx)
    {
        if (gameManager == null) return false;
        switch (mode)
        {
            case Mode.GameBreakingBug: return ctx != null && gameManager.HasRerollableItem(ctx.roller);
            case Mode.LardDiscard: return gameManager.HasLootInHand(owner);
            case Mode.Hourglass: return gameManager.HasChargedItemAnywhere();
            default: return true;
        }
    }

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        switch (mode)
        {
            case Mode.GameBreakingBug: gameManager.BeginGameBreakingBug(player); break;
            case Mode.LardDiscard: gameManager.LardDiscard(player); break;
            case Mode.Hourglass: gameManager.BeginHourglass(player); break;
            case Mode.HeadOfKrampus: gameManager.HeadOfKrampus(player, card); break;
        }
    }

    public override string GetDescription()
    {
        switch (mode)
        {
            case Mode.GameBreakingBug: return "Puedes re-rolear un objeto del jugador que tiró un 1";
            case Mode.LardDiscard: return "Recibiste daño: descarta una carta de Loot";
            case Mode.Hourglass: return "Puedes desactivar un objeto";
            default: return "Tira: 1-3 1 de daño a cada jugador; 4-6 1 de daño a cada monstruo";
        }
    }
}
