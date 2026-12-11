using UnityEngine;

/// <summary>
/// Efecto que le da al jugador un tesoro directo del mazo (sin costo, sin pasar por la tienda).
/// Usado por objetos pasivos con trigger (p.ej. Lazarus' Rags: "gana +1 tesoro").
/// </summary>
[CreateAssetMenu(fileName = "GainTreasureEffect", menuName = "Four Souls/Effects/Gain Treasure")]
public class GainTreasureEffect : CardEffect
{
    [Header("Gain Treasure Settings")]
    [Tooltip("Cantidad de tesoros a dar")]
    public int treasureCount = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null)
        {
            Debug.LogWarning("GainTreasureEffect: player o gameManager es null");
            return;
        }

        for (int i = 0; i < treasureCount; i++)
        {
            gameManager.GrantTreasureToPlayer(player);
        }
    }

    public override string GetDescription()
    {
        return treasureCount == 1
            ? "Gana 1 tesoro"
            : $"Gana {treasureCount} tesoros";
    }
}
