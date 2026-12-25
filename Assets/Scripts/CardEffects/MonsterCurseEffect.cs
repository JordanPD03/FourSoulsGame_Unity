using UnityEngine;

/// <summary>Monstruos y maldiciones: descartar N cartas de Loot (Curse of Amnesia, Cursed Fatty), buscar un objeto de Guppy (Cursed Chest), destruir un alma propia (Curse of Loss).</summary>
[CreateAssetMenu(fileName = "MonsterCurseEffect", menuName = "Four Souls/Effects/Monster Curse (descartar, Guppy, alma)")]
public class MonsterCurseEffect : CardEffect
{
    public enum Mode { DiscardLoot = 0, GuppySearch = 1, DestroyOwnSoul = 2, EndTurn = 3, ActiveKillsPlayer = 4, ActiveForcesDiscard = 5, ActiveSkipsNextTurn = 6, ActiveChoosesPlayerLosesCoins = 7, RichestLosesAllCoins = 8, ActiveChoosesSoulDestroy = 9, LambSoulGift = 10, WeNeedToGoDeeper = 11 }
    public Mode mode = Mode.DiscardLoot;
    [Tooltip("DiscardLoot: cuántas cartas")]
    public int count = 1;

    public override bool CanTriggerWith(GameManager gameManager, PlayerData owner, TriggerContext ctx)
    {
        if (gameManager == null || owner == null) return false;
        switch (mode)
        {
            case Mode.DiscardLoot: return gameManager.HasLootInHand(owner);
            case Mode.DestroyOwnSoul: return owner.souls > 0;
            case Mode.ActiveChoosesSoulDestroy: return gameManager.AnyPlayerHasSouls(null);
            case Mode.LambSoulGift: return gameManager.AnyPlayerHasSouls(gameManager.GetCurrentPlayer());
            case Mode.WeNeedToGoDeeper: return gameManager.HasDeeperTarget();
            default: return true;
        }
    }

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        switch (mode)
        {
            case Mode.DiscardLoot: gameManager.BeginDiscardLootCount(player, count); break;
            case Mode.GuppySearch: gameManager.GrantGuppyItemPublic(player); break;
            case Mode.DestroyOwnSoul: gameManager.BeginDestroyOwnSoulPublic(player); break;
            case Mode.EndTurn: gameManager.CancelEverythingAndEndTurn(gameManager.GetCurrentPlayer()); break;
            case Mode.ActiveKillsPlayer: gameManager.BeginActiveKillPlayer(); break;
            case Mode.ActiveForcesDiscard: gameManager.BeginActiveForceDiscard(count); break;
            case Mode.ActiveSkipsNextTurn: gameManager.ActiveSkipsNextTurn(); break;
            case Mode.ActiveChoosesPlayerLosesCoins: gameManager.BeginActiveChoosesLoseCoins(count); break;
            case Mode.RichestLosesAllCoins: gameManager.BeginRichestLosesAll(); break;
            case Mode.ActiveChoosesSoulDestroy: gameManager.BeginActiveChoosesSoulDestroy(); break;
            case Mode.LambSoulGift: gameManager.BeginLambSoulGift(); break;
            case Mode.WeNeedToGoDeeper: gameManager.BeginWeNeedToGoDeeper(gameManager.GetCurrentPlayer()); break;
        }
    }

    public override string GetDescription()
    {
        switch (mode)
        {
            case Mode.DiscardLoot: return count == 1 ? "Descarta una carta de Loot" : $"Descarta {count} cartas de Loot";
            case Mode.GuppySearch: return "Busca un objeto de Guppy en el mazo de Tesoros y gánalo";
            case Mode.EndTurn: return "Cancela todo lo que no se haya resuelto y termina el turno";
            case Mode.ActiveKillsPlayer: return "El jugador activo mata a un jugador";
            case Mode.ActiveSkipsNextTurn: return "El jugador activo salta su próximo turno";
            case Mode.ActiveChoosesPlayerLosesCoins: return $"El jugador activo elige a un jugador: pierde {count}¢";
            case Mode.RichestLosesAllCoins: return "Elige al jugador con más ¢ (o uno de los empatados): pierde todo su ¢";
            case Mode.ActiveForcesDiscard: return $"El jugador activo fuerza a un jugador a descartar {count} cartas de Loot";
            case Mode.ActiveChoosesSoulDestroy: return "El jugador activo elige a un jugador: destruye un alma que controle";
            case Mode.LambSoulGift: return "El jugador activo puede elegir a otro jugador: este le da un alma que controle";
            case Mode.WeNeedToGoDeeper: return "Pon cualquier número de monstruos no-evento del descarte en la cima del mazo de monstruos";
            default: return "Destruye un alma que controles";
        }
    }
}
