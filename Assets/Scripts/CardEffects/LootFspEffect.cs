using UnityEngine;

/// <summary>Loot del lote FSP2: Pills! (cada otro jugador descarta), Get Out of Jail Card, ? Card.</summary>
[CreateAssetMenu(fileName = "LootFspEffect", menuName = "Four Souls/Effects/Loot FSP2")]
public class LootFspEffect : CardEffect
{
    public enum Mode { EachOtherDiscardLoot = 0, GetOutOfJail = 1, QuestionCard = 2 }
    public Mode mode = Mode.EachOtherDiscardLoot;
    public int count = 1;

    public override bool CanPlayNow(GameManager gameManager, PlayerData owner)
    {
        if (gameManager == null) return false;
        switch (mode)
        {
            case Mode.GetOutOfJail: return owner != null && gameManager.GetCurrentPlayer() == owner; // solo en tu turno activo
            case Mode.QuestionCard: return gameManager.HasPlaceboTarget(allowEternal: true);
            default: return true;
        }
    }

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        switch (mode)
        {
            case Mode.EachOtherDiscardLoot: gameManager.BeginEachOtherDiscardLoot(player, count); break;
            case Mode.GetOutOfJail: gameManager.ActivateJailShield(player); break;
            case Mode.QuestionCard: gameManager.BeginPlacebo(player, card, asLoot: true); break;
        }
    }

    public override string GetDescription()
    {
        switch (mode)
        {
            case Mode.GetOutOfJail: return "Los otros jugadores no pueden jugar cartas de Loot o activar objetos hasta el final del turno";
            case Mode.QuestionCard: return "Elige un objeto: esto copia una de sus habilidades ↷";
            default: return count == 1 ? "Cada otro jugador descarta una carta de Loot" : $"Cada otro jugador descarta {count} cartas de Loot";
        }
    }
}
