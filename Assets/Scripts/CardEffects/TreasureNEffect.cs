using UnityEngine;

/// <summary>Tesoros del lote N: Daddy Long Legs, Black Candle, Forget Me Now y Distant Admiration.</summary>
[CreateAssetMenu(fileName = "TreasureNEffect", menuName = "Four Souls/Effects/Tesoros N")]
public class TreasureNEffect : CardEffect
{
    public enum Mode { DaddyLongLegs = 0, BlackCandle = 1, ForgetMeNow = 2, DistantAdmiration = 3, CursedEyeBuff = 4 }
    public Mode mode = Mode.DaddyLongLegs;

    public override bool CanPlayNow(GameManager gameManager, PlayerData owner)
    {
        if (gameManager == null) return false;
        switch (mode)
        {
            case Mode.BlackCandle: return gameManager.DeckCount(DeckType.Monster) > 0;
            case Mode.DistantAdmiration: return gameManager.HasOtherPlayerWithLoot(owner);
            default: return true;
        }
    }

    // Cursed Eye: solo contra monstruos (en un ataque a un jugador el +3 se suma directo al daño)
    public override bool CanTriggerWith(GameManager gameManager, PlayerData owner, TriggerContext ctx) =>
        mode != Mode.CursedEyeBuff || (gameManager != null && gameManager.IsAttackingMonster(owner));

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        switch (mode)
        {
            case Mode.DaddyLongLegs: gameManager.DamageMonsterOrPlayerChoice(player, 1, null, GameManager.ChoiceSetDaddyLongLegs); break;
            case Mode.BlackCandle: gameManager.BeginBlackCandle(player, card); break;
            case Mode.CursedEyeBuff: gameManager.CursedEyeBuff(player); break;
            case Mode.ForgetMeNow: gameManager.BeginForgetMeNow(player, card); break;
            case Mode.DistantAdmiration: gameManager.BeginDistantAdmiration(player); break;
        }
    }

    public override string GetDescription()
    {
        switch (mode)
        {
            case Mode.DaddyLongLegs: return "Causa 1 de daño a un monstruo o jugador";
            case Mode.BlackCandle: return "Revela las 6 cartas de la cima del mazo de monstruos: da las maldiciones; el resto al fondo";
            case Mode.ForgetMeNow: return "Destruye esto: cada jugador destruye una alma que controle";
            case Mode.CursedEyeBuff: return "+3 de daño para esta tirada de ataque";
            default: return "Otro jugador te da una carta de Loot: la juegas al instante sin gastar tu jugada";
        }
    }
}
