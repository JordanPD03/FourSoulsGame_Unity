using UnityEngine;

/// <summary>Dead Bird: cuando otro jugador tira (el número del disparador), su dueño puede mirar su mano y robarle una carta de Loot.</summary>
[CreateAssetMenu(fileName = "DeadBirdEffect", menuName = "Four Souls/Effects/Dead Bird - Steal From Roller Hand")]
public class DeadBirdEffect : CardEffect
{
    public override bool CanTriggerWith(GameManager gameManager, PlayerData owner, TriggerContext ctx)
    {
        var r = ctx != null ? ctx.roller : null;
        return r != null && owner != null && r != owner && r.hand != null && r.hand.Count > 0;
    }

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        var roller = gameManager.CurrentTrigger != null ? gameManager.CurrentTrigger.roller : null;
        gameManager.BeginDeadBird(player, roller);
    }

    public override string GetDescription() => "Mira la mano de quien tiró y roba una carta de Loot";
}
