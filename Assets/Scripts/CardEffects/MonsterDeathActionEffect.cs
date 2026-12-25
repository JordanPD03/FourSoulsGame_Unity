using UnityEngine;

/// <summary>
/// Efectos "cuando esto muera" en los que decide el jugador activo (lote de Mom!):
/// Pestilence (N de daño dividido entre monstruos/jugadores), Mulliboom (N de daño a un jugador),
/// Peep (busca una carta por nombre en el mazo de Monstruos y la pone en un espacio no atacado),
/// Mom's Eye (mira la mano de un jugador), Mom's Dead Hand (roba un objeto no eterno).
/// </summary>
[CreateAssetMenu(fileName = "MonsterDeathActionEffect", menuName = "Four Souls/Effects/Monster Death Action")]
public class MonsterDeathActionEffect : CardEffect
{
    public enum Mode { SplitDamage = 0, DamagePlayer = 1, SearchMonsterToSlot = 2, ViewPlayerHand = 3, StealItem = 4, RagManRoll = 5, RechargeAllItems = 6, StealRandomLootFromPlayer = 7 }
    public Mode mode = Mode.SplitDamage;
    [Tooltip("SplitDamage / DamagePlayer: cuánto daño")]
    public int amount = 1;
    [Tooltip("SearchMonsterToSlot: nombre de la carta a buscar")]
    public string searchName = "";

    public override bool CanTriggerWith(GameManager gameManager, PlayerData owner, TriggerContext ctx)
    {
        if (gameManager == null) return false;
        if (mode == Mode.SearchMonsterToSlot) return gameManager.MonsterDeckHas(searchName); // Peep: The Bloat ya salió → no hace nada
        return true;
    }

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        switch (mode)
        {
            case Mode.SplitDamage: gameManager.BeginActiveSplitDamage(card, amount); break;
            case Mode.DamagePlayer: gameManager.BeginActiveDamagesPlayer(amount); break;
            case Mode.SearchMonsterToSlot: gameManager.BeginSearchMonsterToSlot(searchName); break;
            case Mode.ViewPlayerHand: gameManager.BeginActiveViewsHand(); break;
            case Mode.StealItem: gameManager.BeginActiveStealsItem(); break;
            case Mode.RagManRoll: gameManager.BeginRagManRoll(card, player); break; // player = quien lo mató
            case Mode.RechargeAllItems: gameManager.RechargeAllItemsOf(gameManager.GetCurrentPlayer()); break;
            case Mode.StealRandomLootFromPlayer: gameManager.BeginStealRandomLootPick(player); break; // Ring of Flies: 'player' = quien tiró
        }
    }

    public override string GetDescription()
    {
        switch (mode)
        {
            case Mode.SplitDamage: return $"El jugador activo causa {amount} de daño dividido entre monstruos o jugadores";
            case Mode.DamagePlayer: return $"El jugador activo causa {amount} de daño a un jugador";
            case Mode.SearchMonsterToSlot: return $"Busca {searchName} en el mazo de Monstruos y ponla en un espacio que no esté siendo atacado";
            case Mode.ViewPlayerHand: return "El jugador activo puede mirar la mano de un jugador";
            case Mode.RagManRoll: return "El jugador activo tira: 1 o 6: esto vuelve a la cima del mazo de Monstruos";
            case Mode.RechargeAllItems: return "El jugador activo recarga cada objeto que controle";
            case Mode.StealRandomLootFromPlayer: return "Roba una carta de Loot al azar de otro jugador";
            default: return "El jugador activo puede robar un objeto no eterno de otro jugador";
        }
    }
}
