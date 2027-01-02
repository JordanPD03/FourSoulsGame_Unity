using UnityEngine;

/// <summary>Eternos del lote R: Lemegeton, Keeper's Bargain e IBS (cancelar tu ataque sobre un monstruo).</summary>
[CreateAssetMenu(fileName = "EternalREffect", menuName = "Four Souls/Effects/Eternos R")]
public class EternalREffect : CardEffect
{
    public enum Mode { Lemegeton = 0, KeepersBargain = 1, IbsCancelMonsterAttack = 2 }
    public Mode mode = Mode.Lemegeton;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        switch (mode)
        {
            case Mode.Lemegeton: gameManager.ActivateLemegeton(player); break;
            case Mode.KeepersBargain: gameManager.ActivateKeepersBargain(player, card); break;
            case Mode.IbsCancelMonsterAttack: gameManager.IbsCancelMonsterAttack(player); break;
        }
    }

    public override bool CanPlayNow(GameManager gameManager, PlayerData owner)
    {
        if (gameManager == null) return false;
        return mode != Mode.IbsCancelMonsterAttack || gameManager.IsAttackingMonster(owner);
    }

    public override string GetDescription()
    {
        switch (mode)
        {
            case Mode.Lemegeton: return "Gana +1 tesoro. La próxima vez que tu turno termine, destruye un objeto no eterno que controles";
            case Mode.KeepersBargain: return "Cada otro jugador puede elegir ganar 1¢. Gana 1¢, luego 1¢ por cada jugador que lo hizo";
            default: return "Cancela tu ataque sobre un monstruo";
        }
    }
}
