# Configuración de la Tienda de Tesoros (World-Space)

## Descripción General

La tienda de tesoros y el mazo de tesoros están implementados **completamente en world-space** usando `SpriteRenderer`. Esto permite que el tablero permanezca fijo cuando la cámara se mueve o hace zoom, mientras que la UI (preview, mano del jugador) permanece fija en pantalla.

## Arquitectura

### World-Space (Tablero)
- **TreasureSlot** (slots de la tienda)
- **TreasureDeckUI** (mazo de tesoros)
- Usan: `SpriteRenderer` + `BoxCollider2D`
- Eventos: `OnMouseDown()`, `OnMouseEnter()`, `OnMouseExit()`

### UI Canvas (Overlay)
- **CardPreviewUI** (vista ampliada de cartas)
- **PlayerBoardDisplay** (mano e items del jugador)
- Usan: `Image` + `RectTransform`
- Eventos: `IPointerClickHandler`, etc.

## Configuración en Unity

### 1. TreasureSlot (Slots de la Tienda)

**Jerarquía:**
```
TreasureShop
  └─ TreasureSlots
      ├─ TreasureSlot_0
      ├─ TreasureSlot_1
      └─ ...
```

**Componentes requeridos en cada TreasureSlot:**
1. **Transform** (posición en el mundo)
2. **SpriteRenderer** (baseSlotRenderer) - sprite del fondo del slot
3. **Child GameObject** con:
   - **SpriteRenderer** (treasureRenderer) - sprite de la carta
4. **BoxCollider2D** - se añade automáticamente
5. **Script: TreasureSlot.cs**

**Inspector del TreasureSlot:**
```
TreasureSlot (Script)
├─ Visual (World Space)
│   ├─ Treasure Renderer: (SpriteRenderer del hijo)
│   ├─ Empty Slot Sprite: (sprite cuando está vacío)
│   └─ Base Slot Renderer: (SpriteRenderer de fondo)
├─ Sizing
│   ├─ Auto Fit Sprite: ✓
│   ├─ Max World Size: (1.2, 1.7)
│   └─ Fit Padding Percent: 0.05
└─ Hover Animation
    ├─ Hover Scale Enabled: ✓
    ├─ Hover Scale Factor: 1.08
    └─ Hover Tween: 0.15
```

**Sorting Layers:**
- Base Slot: `Board` (Order: 0)
- Treasure Card: `Board` (Order: 1)

### 2. TreasureDeckUI (Mazo de Tesoros)

**Jerarquía:**
```
TreasureShop
  └─ TreasureDeck
```

**Componentes requeridos:**
1. **Transform** (posición en el mundo)
2. **SpriteRenderer** - sprite del dorso del mazo
3. **BoxCollider2D** - se añade automáticamente
4. **Script: TreasureDeckUI.cs**

**Inspector del TreasureDeckUI:**
```
TreasureDeckUI (Script)
├─ Configuración
│   └─ Treasure Back Sprite: (sprite del dorso)
├─ Animación de Hover
│   ├─ Hover Scale Factor: 1.08
│   └─ Hover Tween Duration: 0.15
├─ Compra
│   └─ Buy Cost: 10
└─ Animación de Compra
    ├─ Purchase Animation Duration: 0.6
    └─ Purchase Card Prefab: (None - usa sprite)
```

**Sorting Layer:**
- Deck Card: `Board` (Order: 0)

### 3. Configuración de Cámara

**Main Camera:**
- Projection: Orthographic
- Size: ajustable (ej: 5-10)
- Position: (0, 0, -10)

**Puede moverse/hacer zoom** sin afectar la UI overlay.

### 4. Configuración de Canvas (UI)

**Canvas para Preview y PlayerBoard:**
```
Canvas (Screen Space - Overlay)
├─ Render Mode: Screen Space - Overlay
├─ Pixel Perfect: ✓ (opcional)
└─ Canvas Scaler
    ├─ UI Scale Mode: Scale With Screen Size
    ├─ Reference Resolution: (1920, 1080)
    └─ Match: 0.5
```

**Jerarquía del Canvas:**
```
Canvas
├─ CardPreviewUI (lado izquierdo)
└─ Players
    ├─ Player1Board
    │   ├─ Hand
    │   └─ ItemsContainer
    └─ Player2Board
        ├─ Hand
        └─ ItemsContainer
```

## Animación de Compra

### Flujo de la Animación

1. **Click en slot/mazo** (OnMouseDown)
2. **Compra realizada primero** (GameManager.TryBuyFromShopSlot/TryBuyFromTreasureDeck)
3. **Si exitosa, crear sprite volador:**
   - GameObject temporal con SpriteRenderer
   - Posición inicial: slot/mazo (world-space)
   - Posición final: itemsContainer del jugador (convertida de UI a world)
4. **Animación DOTween:**
   - DOPath con arco (PathType.CatmullRom)
   - DOScale reduciendo tamaño
   - Duration: 0.6s
5. **Cleanup:**
   - Destruir sprite volador
   - Refrescar UI del jugador

### Conversión de Coordenadas

**De UI a World (para destino):**
```csharp
private Vector3 GetWorldPositionFromUI(Transform uiTransform)
{
    var rectTransform = uiTransform as RectTransform;
    var canvas = rectTransform.GetComponentInParent<Canvas>();
    Vector2 screenPoint = RectTransformUtility.WorldToScreenPoint(
        canvas.worldCamera, 
        rectTransform.position
    );
    Vector3 worldPos = Camera.main.ScreenToWorldPoint(
        new Vector3(screenPoint.x, screenPoint.y, 10f)
    );
    worldPos.z = 0f;
    return worldPos;
}
```

**Carta voladora (World-Space):**
```csharp
GameObject cardGO = new GameObject("FlyingCard");
SpriteRenderer sr = cardGO.AddComponent<SpriteRenderer>();
sr.sprite = cardSprite;
sr.sortingOrder = 100; // Por encima de todo
```

## Interacción con EventSystem

Los scripts de world-space verifican si el click está sobre UI:

```csharp
private void OnMouseDown()
{
    // No procesar si estamos sobre UI
    if (EventSystem.current != null && 
        EventSystem.current.IsPointerOverGameObject())
        return;
    
    // Procesar click en world-space
    TryBuyFromDeck();
}
```

Esto evita que clicks en la UI activen elementos del tablero.

## Troubleshooting

### Las cartas no se ven al volar
- Verificar Sorting Layer del sprite volador
- Debe estar en "Default" con Order: 100 o superior

### Los clicks no funcionan
- Verificar que BoxCollider2D esté presente
- Verificar que el collider tenga el tamaño correcto
- Revisar que no haya UI bloqueando

### La animación va al lugar incorrecto
- Verificar que Camera.main esté configurada
- Verificar la distancia Z en la conversión (10f)
- Ajustar el valor si la cámara está más lejos/cerca

### El tablero se mueve con la cámara
- NUNCA poner slots/deck dentro de un Canvas
- Los objetos deben ser GameObjects con Transform (no RectTransform)
- Solo añadir RectTransform si están en un Canvas

## Scripts Relacionados

- `TreasureSlot.cs` - Slots de la tienda
- `TreasureDeckUI.cs` - Mazo de tesoros
- `CardPreviewUI.cs` - Preview y animaciones
- `TreasureShopManager.cs` - Gestión de la tienda
- `GameManager.cs` - Lógica de compra

## Cambios Recientes

### v2.0 - World-Space Only
- ✓ Eliminado soporte dual UI/World
- ✓ Solo SpriteRenderer para slots y mazo
- ✓ Animaciones usando world-space sprites
- ✓ Conversión UI-to-World para destinos
- ✓ Eliminados IPointerHandlers de board

### Mejoras Futuras
- [ ] Pool de sprites voladores para optimizar
- [ ] Efectos de partículas en la compra
- [ ] Sonidos de compra/error
- [ ] Animación más elaborada (rotación, fade)
