using UnityEngine;

/// <summary>The High Priestess: elige un jugador o monstruo, luego tira un dado: le causa daño igual al resultado.</summary>
[CreateAssetMenu(fileName = "RollThenDamageEffect", menuName = "Four Souls/Effects/Roll Then Damage")]
public class RollThenDamageEffect : CardEffect
{
    public override bool RequiresTarget => true;
    public override TargetType[] AllowedTargets => new[] { TargetType.Player, TargetType.Monster };

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null || target == null || target.targetType == TargetType.None) return;
        var t = target;
        gameManager.RollDice(6, result =>
        {
            var dmg = CreateInstance<DealDamageEffect>();
            dmg.damageAmount = result;
            dmg.Execute(player, card, gameManager, t);
            Destroy(dmg);
        }, player);
    }

    public override string GetDescription() => "Elige un jugador o monstruo y tira: le causa daño igual al resultado";
}
