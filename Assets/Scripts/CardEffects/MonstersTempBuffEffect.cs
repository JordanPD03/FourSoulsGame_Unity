using UnityEngine;

/// <summary>Cada monstruo en un espacio atacable gana +ataque y/o +dado hasta el final del turno (Cursed Gaper, Daddy Long Legs).</summary>
[CreateAssetMenu(fileName = "MonstersTempBuffEffect", menuName = "Four Souls/Effects/Monsters Temp Buff")]
public class MonstersTempBuffEffect : CardEffect
{
    public int attackDelta = 0;
    public int diceDelta = 0;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        gameManager.ApplyTempBuffToAllMonsters(attackDelta, diceDelta);
    }

    public override string GetDescription() => $"Cada monstruo: {(attackDelta != 0 ? $"+{attackDelta} ataque " : "")}{(diceDelta != 0 ? $"+{diceDelta} dado " : "")}hasta el final del turno";
}
