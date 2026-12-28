using UnityEngine;

/// <summary>Tesoros del lote K que llaman a su rutina en GameManager.</summary>
[CreateAssetMenu(fileName = "TreasureKEffect", menuName = "Four Souls/Effects/Treasure K (D4, D20, D10, Map...)")]
public class TreasureKEffect : CardEffect
{
    public enum Mode { D4 = 0, D20 = 1, D10 = 2, Map = 3, Compass = 4, RerollOwnItem = 5 }
    public Mode mode = Mode.D4;

    public override bool CanPlayNow(GameManager gameManager, PlayerData owner)
    {
        if (gameManager == null) return false;
        if (mode == Mode.D20) return gameManager.HasD20Target();
        if (mode == Mode.RerollOwnItem) return gameManager.HasOwnRerollTarget(owner);
        return true;
    }

    public override bool CanTriggerWith(GameManager gameManager, PlayerData owner, TriggerContext ctx)
    {
        if (gameManager == null) return false;
        if (mode == Mode.D10) return gameManager.HasD10Target();
        return true;
    }

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        switch (mode)
        {
            case Mode.D4: gameManager.BeginD4(player, card); break;
            case Mode.D20: gameManager.BeginD20(player); break;
            case Mode.RerollOwnItem: gameManager.BeginD20(player, ownOnly: true); break; // Pills!: "re-rolea un objeto que controles"
            case Mode.D10: gameManager.BeginD10(player); break;
            case Mode.Map: gameManager.BeginDeckRearrange(player, DeckType.Monster, card, false, 4); break;
            case Mode.Compass: gameManager.BeginDeckRearrange(player, DeckType.Loot, card, false, 4); break;
        }
    }

    public override string GetDescription()
    {
        switch (mode)
        {
            case Mode.D4: return "Destruye esto: un jugador re-rolea todos sus objetos";
            case Mode.D20: return "Re-rolea un objeto";
            case Mode.RerollOwnItem: return "Re-rolea un objeto que controles";
            case Mode.D10: return "Puedes poner la cima del mazo de monstruos en un espacio";
            case Mode.Map: return "Mira las 4 cartas de la cima del mazo de monstruos y ordénalas";
            default: return "Mira las 4 cartas de la cima del mazo de Loot y ordénalas";
        }
    }
}
