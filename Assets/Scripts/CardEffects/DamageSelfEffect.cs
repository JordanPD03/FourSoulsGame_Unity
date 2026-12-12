using UnityEngine;

/// <summary>El jugador que ejecuta el efecto recibe daño (usado con AllPlayersEffect: "cada jugador recibe N de daño").</summary>
[CreateAssetMenu(fileName = "DamageSelfEffect", menuName = "Four Souls/Effects/Damage Self")]
public class DamageSelfEffect : CardEffect
{
    public int amount = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.ChangePlayerHealth(player, -amount);
    }

    public override string GetDescription() => $"Recibe {amount} de daño";
}
