using UnityEngine;

/// <summary>Finger!: cuando otro jugador tira (el número del disparador), puedes intercambiar un objeto tuyo no eterno con uno suyo.</summary>
[CreateAssetMenu(fileName = "FingerEffect", menuName = "Four Souls/Effects/Finger - Swap With Roller")]
public class FingerEffect : CardEffect
{
    public override bool CanTriggerWith(GameManager gameManager, PlayerData owner, TriggerContext ctx) =>
        gameManager != null && ctx != null && gameManager.CanFingerSwap(owner, ctx.roller);

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginFinger(player, gameManager.CurrentTrigger != null ? gameManager.CurrentTrigger.roller : null);
    }

    public override string GetDescription() => "Puedes intercambiar un objeto con quien tiró";
}
