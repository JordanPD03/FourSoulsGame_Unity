using UnityEngine;

/// <summary>Efectos de habitación (Dice Rooms, Eden's Blessing, Key Master, Restock Machine, Planetarium). 'player' = jugador activo / quien usa la habilidad.</summary>
[CreateAssetMenu(fileName = "RoomActionEffect", menuName = "Four Souls/Effects/Room - Action")]
public class RoomActionEffect : CardEffect
{
    public enum Mode
    {
        RerollEveryItemInPlay = 0,   // Dice Room!!!!: cada jugador re-rolea cada uno de sus objetos
        DiscardEveryMonster = 1,     // Dice Room!!!!!: pon cada monstruo en el descarte
        DiscardShop = 2,             // Dice Room!!!: pon cada objeto de la tienda en el descarte
        RerollActivePlayerItems = 3, // Dice Room!: el jugador activo re-rolea cada objeto que controle
        DiceRoomSix = 4,             // Dice Room!!!!!!: re-rolea todo, descartan su mano y lootean 3, monstruos al descarte
        EdensBlessing = 5,           // Eden's Blessing: el activo puede re-rolear un objeto que controle
        KeyMaster = 6,               // Key Master: tira (3 veces si descartó una "Key"); 5-6: +1 tesoro
        RestockMachine = 7,          // Restock Machine: tienda o monstruos (no atacados) al descarte
        Planetarium = 8,             // Planetarium: el activo puede ganar +1 tesoro
        Mirror = 9,                  // The Mirror: el activo puede pagar ♥ hasta quedar en 1 (+1 tesoro por monstruo muerto este turno)
    }

    public Mode mode;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        switch (mode)
        {
            case Mode.RerollEveryItemInPlay: gameManager.BeginRerollEveryItem(null); break;
            case Mode.DiscardEveryMonster: gameManager.DiscardEveryMonsterInPlay(); break;
            case Mode.DiscardShop: gameManager.DiscardWholeShop(); break;
            case Mode.RerollActivePlayerItems: if (player != null) gameManager.BeginRerollEveryItem(player); break;
            case Mode.DiceRoomSix: gameManager.BeginDiceRoomSix(); break;
            case Mode.EdensBlessing: gameManager.BeginEdensBlessing(player); break;
            case Mode.KeyMaster: gameManager.BeginKeyMaster(player, gameManager.RoomCostDiscard); break;
            case Mode.RestockMachine: gameManager.BeginRestockMachine(player); break;
            case Mode.Planetarium: gameManager.BeginPlanetarium(player); break;
            case Mode.Mirror: gameManager.BeginMirror(player); break;
        }
    }

    public override string GetDescription()
    {
        switch (mode)
        {
            case Mode.RerollEveryItemInPlay: return "Cada jugador re-rolea cada uno de sus objetos";
            case Mode.DiscardEveryMonster: return "Pon cada monstruo en el descarte";
            case Mode.DiscardShop: return "Pon cada objeto de la tienda en el descarte";
            case Mode.RerollActivePlayerItems: return "El jugador activo re-rolea cada objeto que controle";
            case Mode.DiceRoomSix: return "Re-rolea cada objeto en juego, cada jugador descarta su mano y lootea 3, pon cada monstruo en el descarte";
            case Mode.KeyMaster: return "Tira (3 veces si descartaste una carta con \"Key\" en su nombre): 5-6 gana +1 tesoro";
            case Mode.RestockMachine: return "Pon cada objeto de la tienda o cada monstruo que no esté siendo atacado en el descarte";
            case Mode.Planetarium: return "El jugador activo puede ganar +1 tesoro";
            case Mode.Mirror: return "El jugador activo puede pagar vida hasta quedar en 1; si lo hace, gana +1 tesoro por cada monstruo que muera este turno";
            default: return "El jugador activo puede re-rolear un objeto que controle";
        }
    }
}
