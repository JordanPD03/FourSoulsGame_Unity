using UnityEngine;

/// <summary>Bomb Bum (habitación): tira (3 veces si la carta de Loot descartada como costo tiene "Bomb" en su nombre). 1-4: 1 de daño a un monstruo o jugador; 5-6: recibe 1 de daño.</summary>
[CreateAssetMenu(fileName = "BombBumEffect", menuName = "Four Souls/Effects/Bomb Bum (room)")]
public class BombBumEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginBombBum(player, gameManager.RoomCostDiscard);
    }

    public override string GetDescription() => "Tira (3 veces si descartaste una bomba): 1-4 causa 1 de daño a un monstruo o jugador; 5-6 recibes 1 de daño";
}
