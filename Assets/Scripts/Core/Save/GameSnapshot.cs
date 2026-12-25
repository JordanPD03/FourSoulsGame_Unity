using System;
using System.Collections.Generic;

/// <summary>
/// Foto completa de una partida en un momento quieto (sin cadena, combate ni elecciones pendientes), para guardar/cargar.
/// Las cartas se guardan una sola vez en 'cards' (uid = índice en la lista) y todo lo demás las referencia por uid.
/// Cada carta guarda su cardId (se reconstruye desde su asset) y solo los valores que difieren del asset (vida, contadores, girada...).
/// </summary>
[Serializable]
public class GameSnapshot
{
    public const int CurrentVersion = 1;

    // ---- Cabecera (lista de guardados) ----
    public int version = CurrentVersion;
    public string gameId;
    public string savedAt;          // "yyyy-MM-dd HH:mm"
    public bool autosave;
    public int turnNumber;

    // ---- Turno ----
    public bool startOfTurn;        // true: al cargar empieza el turno de turnPlayer desde el principio
    public int turnPlayer;
    public int phase;
    public float turnTimeRemaining;

    // ---- Cartas y mesa ----
    public List<CardState> cards = new List<CardState>();
    public List<PlayerState> players = new List<PlayerState>();
    public int[] lootDeck, treasureDeck, monsterDeck, roomDeck;
    public int[] lootDiscard, treasureDiscard, monsterDiscard, roomDiscard;
    public int[] shop;              // uid o -1 (espacio vacío)
    public int activeMonsterSlots;
    public List<SlotState> slots = new List<SlotState>();
    public int currentRoom = -1;
    public int roomHealth;
    public int[] bonusSouls;
    public int[] bonusSoulWinners;
    public List<FieldState> gm = new List<FieldState>();
}

[Serializable]
public class CardState
{
    public int id;
    public int copySrc = -1;        // Diplopia / Modeling Clay / Placebo: uid de la carta copiada
    public int copyMode;            // 1 = copia temporal (Diplopia), 2 = permanente (Modeling Clay)
    public bool copyOneShot;
    public string[] f;              // nombres de campos que difieren del asset
    public string[] v;              // sus valores
}

[Serializable]
public class PlayerState
{
    public string machineId;
    public string name;
    public int character;
    public int souls;
    public string[] f;
    public string[] v;
    public int[] hand, active, passive, soulCards;
    public int[] extraSoulKeys, extraSoulVals;
}

[Serializable]
public class SlotState
{
    public int baseCard = -1;
    public int[] over;
}

[Serializable]
public class FieldState
{
    public string n;
    public string v;
}

/// <summary>Lo que muestra la lista de guardados (se lee sin reconstruir nada).</summary>
public class SaveInfo
{
    public string path;
    public string fileName;
    public GameSnapshot snap;
    public DateTime writeTime;
    public bool IsAuto => snap != null && snap.autosave;
}
