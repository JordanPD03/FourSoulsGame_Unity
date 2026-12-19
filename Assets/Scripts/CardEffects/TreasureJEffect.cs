using UnityEngine;

/// <summary>Tesoros del lote J que llaman a su rutina en GameManager.</summary>
[CreateAssetMenu(fileName = "TreasureJEffect", menuName = "Four Souls/Effects/Treasure J (Starter Deck, Blue Map...)")]
public class TreasureJEffect : CardEffect
{
    public enum Mode { StarterDeck = 0, BlueMap = 1, Battery = 2, TechXKill = 3, TarotCloth = 4, SuicideKing = 5 }
    public Mode mode = Mode.StarterDeck;

    public override bool RequiresTarget => mode == Mode.TechXKill;
    public override TargetType[] AllowedTargets => mode == Mode.TechXKill ? new[] { TargetType.Player, TargetType.Monster } : System.Array.Empty<TargetType>();

    public override bool CanPlayNow(GameManager gameManager, PlayerData owner)
    {
        if (gameManager == null) return false;
        if (mode == Mode.Battery) return gameManager.HasOtherRechargeableItem(null);
        return true;
    }

    public override bool CanTriggerWith(GameManager gameManager, PlayerData owner, TriggerContext ctx)
    {
        if (gameManager == null) return false;
        switch (mode)
        {
            case Mode.StarterDeck: return gameManager.StarterDeckReady(owner);
            case Mode.TarotCloth: return gameManager.TarotClothCanTrigger(owner, ctx);
            default: return true;
        }
    }

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        switch (mode)
        {
            case Mode.StarterDeck: gameManager.ResolveStarterDeck(player); break;
            case Mode.BlueMap: gameManager.BeginBlueMap(player, card); break;
            case Mode.Battery: gameManager.BeginRechargeChoice(player, false, card); break;
            case Mode.TechXKill: gameManager.TechXKill(player, target); break;
            case Mode.TarotCloth: gameManager.ResolveTarotCloth(player); break;
            case Mode.SuicideKing: gameManager.LootHoldingChain(player, 3); break;
        }
    }

    public override string GetDescription()
    {
        switch (mode)
        {
            case Mode.StarterDeck: return "Con 8 cartas de Loot o más en la mano: lootea 2";
            case Mode.BlueMap: return "Mira las 4 cartas de la cima del mazo de Tesoros y ordénalas";
            case Mode.Battery: return "Recarga otro objeto";
            case Mode.TechXKill: return "Mata a un jugador o monstruo";
            case Mode.SuicideKing: return "Lootea 3";
            default: return "Quien tiró el 4 te da una carta de Loot";
        }
    }
}
