using UnityEngine;

/// <summary>Tesoros del lote Q: Telepathy for Dummies, Smart Fly, Rubber Cement, Red Candle, Rainbow Baby y The Wiz. (Polyphemus no tiene efecto.)</summary>
[CreateAssetMenu(fileName = "TreasureQEffect", menuName = "Four Souls/Effects/Tesoros Q")]
public class TreasureQEffect : CardEffect
{
    public enum Mode { TelepathyRoll = 0, SmartFly = 1, SmartFlyRecharge = 2, RubberCementHit = 3, RedCandle = 4, RainbowBaby = 5, WizHit = 6, RainbowLoot = 7, RainbowCoins = 8, RainbowDamage = 9 }
    public Mode mode = Mode.TelepathyRoll;

    public override bool CanTriggerWith(GameManager gameManager, PlayerData owner, TriggerContext ctx)
    {
        if (gameManager == null) return false;
        if (mode == Mode.SmartFlyRecharge) return gameManager.SmartFlyExhausted(owner); // "puedes recargar esto": solo si está desactivado
        return base.CanTriggerWith(gameManager, owner, ctx);
    }

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        switch (mode)
        {
            case Mode.TelepathyRoll: gameManager.TelepathyRoll(player, card); break;
            case Mode.SmartFly: gameManager.BeginSmartFly(player); break;
            case Mode.SmartFlyRecharge: gameManager.SmartFlyRecharge(player); break;
            case Mode.RubberCementHit: gameManager.DamageMonsterOrPlayerChoice(player, 1, null, GameManager.ChoiceSetRubberCement); break;
            case Mode.RedCandle: gameManager.BeginRedCandle(player, card); break;
            case Mode.RainbowBaby:
            case Mode.RainbowLoot: gameManager.RainbowBaby(player, 0); break;
            case Mode.RainbowCoins: gameManager.RainbowBaby(player, 1); break;
            case Mode.RainbowDamage: gameManager.RainbowBaby(player, 2); break;
            case Mode.WizHit: gameManager.BeginWizHit(player); break;
        }
    }

    public override string GetDescription()
    {
        switch (mode)
        {
            case Mode.TelepathyRoll: return "Tira: puedes cambiar tu próxima tirada de este turno a este resultado";
            case Mode.SmartFly: return "Mira la cima de un mazo: al descarte o de vuelta a la cima";
            case Mode.SmartFlyRecharge: return "Recibiste daño: recarga Smart Fly";
            case Mode.RubberCementHit: return "Causa 1 de daño a un monstruo o jugador";
            case Mode.RedCandle: return "Elige un número: cada vez que salga este turno, 1 de daño a un monstruo o jugador";
            case Mode.RainbowBaby:
            case Mode.RainbowLoot: return "Cada jugador lootea 1";
            case Mode.RainbowCoins: return "Cada jugador gana 2¢";
            case Mode.RainbowDamage: return "Cada jugador recibe 1 de daño";
            default: return "Causa 1 de daño a otro monstruo o jugador";
        }
    }
}
