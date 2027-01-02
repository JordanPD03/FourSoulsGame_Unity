using UnityEngine;

/// <summary>Classic Roller: elige una tirada; su dueño la vuelve a tirar con 2 dados; elige a otro jugador, que decide cuál queda.</summary>
[CreateAssetMenu(fileName = "ClassicRollerEffect", menuName = "Four Souls/Effects/Classic Roller")]
public class ClassicRollerEffect : RollModifierEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || gameManager.Chain.CurrentLink == null) return;
        gameManager.BeginClassicRoller(player, card);
    }

    protected override void ApplyToRoll(GameManager gameManager) { }

    public override string GetDescription() => "Elige una tirada: se vuelve a tirar con 2 dados y otro jugador elige el resultado";
}
