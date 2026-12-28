using UnityEngine;

/// <summary>Monstruos del lote Q: Boss Rush!.</summary>
[CreateAssetMenu(fileName = "MonsterQEffect", menuName = "Four Souls/Effects/Monstruos Q")]
public class MonsterQEffect : CardEffect
{
    public enum Mode { BossRush = 0 }
    public Mode mode = Mode.BossRush;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        var who = gameManager.GetCurrentPlayer() ?? player;
        if (mode == Mode.BossRush) gameManager.BeginBossRush(who, card);
    }

    public override string GetDescription() =>
        "Revela la cima del mazo de monstruos hasta revelar 2 jefes: van a espacios que no estén siendo atacados, el resto al descarte. El jugador activo debe atacar una vez adicional a uno de ellos.";
}
