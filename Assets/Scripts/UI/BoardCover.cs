using DG.Tweening;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Mientras se eligen personajes (y durante la presentación de las almas globales) el tablero no se ve: una copia del fondo
/// de la mesa (el SpriteRenderer del objeto "Board") se dibuja por encima de todos los elementos del tablero. La pantalla de
/// selección de personaje se sube por encima de esa copia. Al terminar (Reveal) la copia se desvanece y aparece todo.
/// Las animaciones de las almas globales (orden 2990+) y los paneles con canvas propio de orden alto quedan por encima.
/// </summary>
public class BoardCover : MonoBehaviour
{
    private const string GameSceneName = "MainScene";
    private const int CoverOrder = 2900;
    private const int SelectionCanvasOrder = 2950;

    public static bool Active => s_instance != null && s_instance._cover != null && !s_instance._revealing;

    private static BoardCover s_instance;
    private SpriteRenderer _cover;
    private bool _revealing;
    private Canvas _selectionCanvas, _mainCanvas;
    private int _selectionCanvasOrder, _mainCanvasOrder;
    private readonly System.Collections.Generic.List<CanvasGroup> _hiddenUi = new System.Collections.Generic.List<CanvasGroup>();
    // Elementos de la interfaz principal que son parte del "tablero" y se ocultan mientras tanto
    private static readonly string[] HiddenUiNames = { "TurnTimer", "TurnAnouncer", "DiceRoller" };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        SceneManager.sceneLoaded += HandleSceneLoaded;
        var active = SceneManager.GetActiveScene();
        if (active.name == GameSceneName) Create();
    }

    private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == GameSceneName) Create();
    }

    private static void Create()
    {
        if (s_instance != null) Destroy(s_instance.gameObject);
        s_instance = new GameObject("BoardCover").AddComponent<BoardCover>();
    }

    private void Start()
    {
        var board = GameObject.Find("Board");
        var bgSr = board != null ? board.GetComponent<SpriteRenderer>() : null;
        if (bgSr == null || bgSr.sprite == null) { Destroy(gameObject); return; }

        // Copia exacta del fondo (misma posición, escala y modo de dibujo), por encima de todo el tablero
        var go = new GameObject("BoardCoverSprite");
        go.transform.SetParent(transform, false);
        go.transform.position = bgSr.transform.position;
        go.transform.rotation = bgSr.transform.rotation;
        go.transform.localScale = bgSr.transform.lossyScale;
        _cover = go.AddComponent<SpriteRenderer>();
        _cover.sprite = bgSr.sprite;
        _cover.color = bgSr.color;
        _cover.drawMode = bgSr.drawMode;
        if (bgSr.drawMode != SpriteDrawMode.Simple) _cover.size = bgSr.size;
        _cover.flipX = bgSr.flipX; _cover.flipY = bgSr.flipY;
        _cover.sortingLayerID = bgSr.sortingLayerID;
        _cover.sortingOrder = CoverOrder;

        // La pantalla de selección de personaje va por encima de la copia
        var sel = GameObject.Find("CharacterSelectionCanvas");
        _selectionCanvas = sel != null ? sel.GetComponent<Canvas>() : null;
        if (_selectionCanvas != null)
        {
            _selectionCanvasOrder = _selectionCanvas.sortingOrder;
            _selectionCanvas.sortingOrder = SelectionCanvasOrder;
        }

        // El canvas principal (vista previa de cartas, paneles) también va por encima, para poder ver en grande un personaje
        // con clic derecho; sus partes del tablero (reloj, anuncio de turno, dado) se ocultan.
        var main = GameObject.Find("Canvas");
        _mainCanvas = main != null ? main.GetComponent<Canvas>() : null;
        if (_mainCanvas != null)
        {
            _mainCanvasOrder = _mainCanvas.sortingOrder;
            _mainCanvas.sortingOrder = SelectionCanvasOrder + 10;
            foreach (var n in HiddenUiNames)
            {
                var t = _mainCanvas.transform.Find(n);
                if (t == null) continue;
                var cg = t.GetComponent<CanvasGroup>();
                if (cg == null) cg = t.gameObject.AddComponent<CanvasGroup>();
                cg.alpha = 0f;
                _hiddenUi.Add(cg);
            }
        }
    }

    private void OnDestroy()
    {
        if (s_instance == this) s_instance = null;
    }

    /// <summary>Muestra el tablero: la copia del fondo se desvanece.</summary>
    public static void Reveal(float fade = 0.6f)
    {
        var c = s_instance;
        if (c == null || c._revealing) return;
        c._revealing = true;
        if (c._selectionCanvas != null) c._selectionCanvas.sortingOrder = c._selectionCanvasOrder;
        if (c._mainCanvas != null) c._mainCanvas.sortingOrder = c._mainCanvasOrder;
        foreach (var cg in c._hiddenUi) if (cg != null) cg.DOFade(1f, fade).SetUpdate(true);
        if (c._cover == null) { Destroy(c.gameObject); return; }
        c._cover.DOFade(0f, fade).SetUpdate(true).OnComplete(() => { if (c != null) Destroy(c.gameObject); });
    }
}
