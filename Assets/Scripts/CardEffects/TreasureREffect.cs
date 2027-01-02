using UnityEngine;

/// <summary>Objetos iniciales del lote de personajes R: Soulbond, Sibling Rivalry y Book of Virtues.</summary>
[CreateAssetMenu(fileName = "TreasureREffect", menuName = "Four Souls/Effects/Tesoros R")]
public class TreasureREffect : CardEffect
{
    public enum Mode { SoulbondKill = 0, SiblingMark = 1, VirtuesHit = 2 }
    public Mode mode = Mode.SoulbondKill;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || player == null) return;
        switch (mode)
        {
            case Mode.SoulbondKill: gameManager.BeginSoulbondKill(player); break;
            case Mode.SiblingMark: gameManager.BeginSiblingRivalry(player); break;
            case Mode.VirtuesHit: gameManager.DamageMonsterOrPlayerChoice(player, 1, null, GameManager.ChoiceSetVirtues); break;
        }
    }

    public override string GetDescription() =>
        mode == Mode.SoulbondKill ? "Elige a otro jugador: ese jugador muere"
        : mode == Mode.SiblingMark ? "Elige a un jugador no activo: tira junto al próximo ataque del jugador activo"
        : "Causa 1 de daño a un monstruo o jugador";
}
