using UnityEngine;

/// <summary>
/// Descarta la mano de Loot y luego loota N cartas: a TODOS los jugadores (Dice Room) o solo al jugador que
/// ejecuta el efecto (I Am Error: "descarta tu mano").
/// </summary>
[CreateAssetMenu(fileName = "AllPlayersDiscardHandAndLootEffect", menuName = "Four Souls/Effects/Room - All Discard Hand And Loot")]
public class AllPlayersDiscardHandAndLootEffect : CardEffect
{
    [Tooltip("Cartas de Loot que roba cada jugador después de descartar")]
    public int lootCount = 3;
    [Tooltip("Si está marcado, solo afecta al jugador que ejecuta el efecto (el que tiró el dado)")]
    public bool onlyRoller = false;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        gameManager.DiscardHandAndLootAll(lootCount, onlyRoller ? player : null);
    }

    public override string GetDescription() => onlyRoller ? $"Descartas tu mano y looteas {lootCount}" : $"Todos descartan su mano y lootean {lootCount}";
}
