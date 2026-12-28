using UnityEngine;

/// <summary>Library Card: juega una carta de Loot adicional en este turno (solo en tu turno).</summary>
[CreateAssetMenu(fileName = "LibraryCardEffect", menuName = "Four Souls/Effects/Library Card - Extra Loot Play")]
public class LibraryCardEffect : CardEffect
{
    [Tooltip("Jugadas de Loot extra (Library Card 1, Succubus 2)")] public int count = 1;
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        for (int i = 0; i < Mathf.Max(1, count); i++) gameManager.GrantBonusLootPlay(player);
    }

    /// <summary>Solo en tu turno: fuera de él solo se juega Loot con la habilidad del personaje.</summary>
    public override bool CanPlayNow(GameManager gameManager, PlayerData owner)
    {
        if (gameManager == null || owner == null) return false;
        var cur = gameManager.GetCurrentPlayer();
        return cur != null && cur.playerId == owner.playerId;
    }

    public override string GetDescription() => count > 1 ? $"Puedes jugar hasta {count} cartas de Loot adicionales en este turno" : "Juega una carta de Loot adicional en este turno";
}
