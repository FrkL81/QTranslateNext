# QTranslateNext

Herramienta de escritorio para Windows 10/11 que traduce texto seleccionado con un modelo LLM compatible con OpenAI. Ventana compacta, resultados en streaming, atajos globales y residente en la bandeja. Sin telemetría.

Implementación del MVP según `spec.md` v0.8.0 y `contracts.md` v2.2, con las correcciones y mejoras de las órdenes 002 a 008 (documentación de diseño en `docs/`, carpeta ignorada por git).

La versión actual es **0.8.0** y está centralizada en `Directory.Build.props`: se refleja en los ensamblados, en las propiedades del `.exe` y en el log de arranque (`version=0.8.0+<hash>`). Hasta alcanzar 1.0 se usa una política de versionado incremental `0.x.y`, con un commit por hito (`V1`–`V4` en esta entrega).

## Requisitos

- Windows 10/11
- Para compilar desde el código: .NET 10 SDK (fijado en `global.json`)
- Para ejecutar el `.exe` portable: **.NET 10 Desktop Runtime** (`Microsoft.WindowsDesktop.App`) instalado en Windows
- Un endpoint compatible con la API de OpenAI (OpenAI, Ollama, LM Studio, un gateway propio, etc.)

No hay modelo ni endpoint por defecto: debes configurarlos.

## Compilación y ejecución

```powershell
dotnet build -c Release
dotnet test
dotnet run --project src/QTranslateNext.App
```

Para probar la interfaz sin un modelo real:

```powershell
$env:QTN_MOCK = "1"
dotnet run --project src/QTranslateNext.App
```

`QTN_MOCK=1` activa un proveedor simulado que emite el texto por fragmentos; permite comprobar el streaming y la cancelación.

## Publicación portable (archivo único)

El perfil `PortableWinX64` genera **un único `.exe` dependiente del framework** (`SelfContained=false`): el equipo de destino necesita tener instalado **.NET 10 Desktop/Runtime** (`Microsoft.WindowsDesktop.App`). Desde la raíz del repositorio:

```powershell
dotnet publish src/QTranslateNext.App/QTranslateNext.App.csproj -c Release -p:PublishProfile=PortableWinX64
```

El resultado es `publish/win-x64/QTranslateNext.App.exe` (104.623.882 bytes, ~99,78 MiB; `win-x64`, `PublishSingleFile`, sin DLLs ni PDBs al lado). El perfil `Properties/PublishProfiles/PortableWinX64.pubxml` fija `win-x64`, archivo único, bibliotecas nativas extraídas y sin `PublishTrimmed` (para no romper reflexión de Avalonia, Lingua o `System.Text.Json`). El SDK 10 no permite comprimir un *single-file* framework-dependent (`NETSDK1176`), así que la compresión se anula solo en este modo; el perfil conserva la preferencia para publicaciones autocontenidas. `publish/` está ignorado por git.

Los modelos de Lingua se incrustan como recursos en la aplicación y se extraen la primera vez a `%TEMP%\QTranslateNext\LinguaModels`; por eso no hay una carpeta `Lingua` junto al `.exe`. Copia solo el `.exe` a otra máquina Windows x64 con .NET 10 Desktop y ejecútalo. Para probarlo sin endpoint: `$env:QTN_MOCK="1"; .\QTranslateNext.App.exe`.

Si necesitas llevarlo a un equipo **sin .NET instalado**, genera una variante autocontenida:

```powershell
dotnet publish src/QTranslateNext.App/QTranslateNext.App.csproj -c Release -p:PublishProfile=PortableWinX64 --self-contained true -p:EnableCompressionInSingleFile=true
```

Esa variante vuelve a ocupar ~118 MiB (incluye el runtime), tamaño del ejecutable anterior a la orden 006.

## Configuración de un modelo

1. Abre **Ajustes** (botón de la barra superior o menú de bandeja).
2. Pestaña **Conexión**:
   - **Endpoint**: p. ej. `http://localhost:11434/v1` (Ollama), `https://api.openai.com/v1` o una base sin `/v1` como `http://127.0.0.1:31415`. Si el servidor responde 404, la app prueba automáticamente la variante alternativa y la recuerda durante la sesión.
   - **Clave API**: opcional con proveedores locales; se guarda cifrada con DPAPI, nunca en `settings.json`.
   - **Modelo**: escríbelo o usa **Listar modelos** (`GET {endpoint}/models`). La selección se conserva al cerrar y reiniciar.
   - **Probar conexión** lista modelos y hace una traducción mínima real (`Hello` al idioma principal) con el modelo elegido; muestra el resultado o el error con código HTTP y URL exacta (sin clave).
3. Pestaña **Idiomas y perfil**: edita la lista de códigos BCP 47 disponibles (por defecto `es, en, pt-BR, fr, de, it, zh-Hans`), elige principal, secundario y perfil (`Standard`, `Technical`, `Programming`, `Academic`, `Informal`). Los códigos inválidos se ignoran con un aviso; principal y secundario siempre quedan incluidos. Los cambios se reflejan al instante en los desplegables de la ventana principal y del historial.
4. Pulsa **Guardar**. El indicador de la barra muestra `proveedor · modelo`.

Deja **origen y destino en `auto`** para traducción bidireccional: el detector local (Lingua, modo de baja precisión) decide; si detecta el idioma principal traduce al secundario, y en cualquier otro caso al principal. La barra de estado muestra el par realmente usado, p. ej. `Completado (en → es)` o `Desde caché (es → en)`, sin cambiar los selectores.

Cada **captura global** (`Ctrl+Alt+Q`, doble copia o *Traducir portapapeles*) vuelve a poner `auto → auto`, de modo que `en → es` y `es → en` se detectan por separado aunque antes hubieras forzado un par. El botón **Traducir** (`Ctrl+Enter`) conserva los idiomas elegidos en los combos, para ajustar la salida o retraducir. Guardar ajustes ya no vacía los desplegables: la selección se restaura y cae a `auto` solo si el código desaparece de la lista configurada.

Si el proveedor devuelve un error de clave, límite de uso o caída, la ventana muestra un mensaje claro y un botón **Reintentar**. No se muestra texto parcial como si fuera la traducción completa. Si el modelo agota su contexto, la aplicación ofrece traducir por partes automáticamente.

## Atajos

| Atajo | Acción |
| :--- | :--- |
| `Ctrl+Alt+Q` | Captura la selección de la aplicación activa y traduce |
| `Ctrl+C` dos veces (≤ 500 ms) | Traduce el contenido del portapapeles |
| `Ctrl+Alt+W` | Muestra/oculta la ventana (nuevo valor por defecto) |
| `Ctrl+Enter` | Traducir ahora |
| `Ctrl+Shift+Enter` | Reemplazar la selección en la aplicación de origen |
| `Esc` | Cancela si está traduciendo; si no, oculta la ventana |
| `Ctrl+Shift+C` | Copiar la traducción |
| `Ctrl+L` | Foco en el texto de origen |
| `Ctrl+Shift+S` | Intercambiar idiomas |

Todos son configurables en **Ajustes → Atajos** (se admiten `F1` a `F12`). Los `settings.json` anteriores con `Ctrl+Alt+Space` se migran **una sola vez** a `Ctrl+Alt+W` al arrancar (el log registra `settings migrated schema=0->2`); cualquier otro atajo elegido por el usuario se respeta y, desde la versión 2 del esquema, incluso `Ctrl+Alt+Space` se conserva si lo vuelves a seleccionar. El botón **Restaurar por defecto** de esa pestaña devuelve `Ctrl+Alt+Q`, `Ctrl+Alt+W`, doble copia a 500 ms y portapapeles restaurado; aplica pulsando **Guardar**. La bandeja ofrece *Mostrar*, *Traducir portapapeles*, *Pausar atajos*, *Ajustes* y *Salir*. La captura ocurre **antes** de mostrar o activar la ventana, para que el foco siga en la aplicación de origen; espera a que se suelten los modificadores y usa `Ctrl+Insert` como segundo intento.

La barra inferior incluye **Traducir**, **Limpiar** y **Reemplazar**. Si llega un nuevo texto por atajo mientras traduce, se cancela la traducción anterior y se procesa el nuevo. **Limpiar** cancela, vacía origen/resultado/error, olvida la ventana de origen y devuelve el foco al campo de origen. Redimensionar o mover la ventana ya no restablece el idioma, el perfil ni el proveedor elegidos.

**Reemplazar** (`Ctrl+Shift+Enter`) solo está habilitado cuando la traducción provino de una captura de selección (`Ctrl+Alt+Q` o doble copia), hay texto traducido y no hay traducción en curso. Al pulsarlo, la ventana se oculta, se devuelve el foco a la ventana de origen verificando que sigue existiendo y que realmente recuperó el foco, se pega la traducción con `Ctrl+V` simulado y se restaura el portapapeles original (si *Restaurar portapapeles* está activado). Si la ventana se cerró o no recupera el foco en ~300 ms, **no se pega nada** y la barra muestra *No se pudo reemplazar en la aplicación de origen*. *Traducir portapapeles* desde la bandeja no captura selección, así que desactiva el botón.

## Interfaz y temas

Por defecto la ventana abre a **640 × 360 px** (proporción 16:9; mínimo 420 × 260), en estado normal y centrada en pantalla. Dentro de la misma sesión conserva el tamaño y la última posición al ocultarla y volver a mostrarla, sin escribirlos en `settings.json`. En **Ajustes → Apariencia**, la opción **Recordar tamaño y posición de la ventana al reiniciar** (desactivada por defecto) permite restaurar ancho, alto, posición y maximizado tras reiniciar. Origen y traducción son tarjetas redondeadas; el par resuelto aparece como una insignia discreta, el proveedor se recorta con elipsis y los mensajes largos de estado nunca empujan los botones. El botón **⇄** usa un icono vectorial nítido a cualquier DPI y *Fijar* mantiene un borde sutil cuando está activo. El panel de historial mide 300 px, con **Buscar** siempre visible y las flechas de paginación juntas.

Hay cuatro temas en **Ajustes → Apariencia**: **Oscuro**, **Claro**, **Suave (intermedio)** y **Sistema**. *Suave* usa una pizarra equilibrada (`#252A34` / `#2F3643` / `#282E39`) con acento índigo; se aplica en caliente. Los antiguos valores `dark`, `light` y `system` de `settings.json` siguen leyéndose correctamente.

Con **Iniciar minimizada en la bandeja** activado, la ventana no se crea como principal ni se muestra: solo quedan el icono de bandeja y los atajos, y el log registra `startup mode=minimized-to-tray`. Un `Maximized=true` heredado de `settings.json` no se impone; la primera apertura (*Mostrar*, `Ctrl+Alt+W`, `Ctrl+Alt+Q`, portapapeles o segunda instancia) usa tamaño normal. La ventana oculta o minimizada nunca sobrescribe la geometría guardada. Al cerrar con **X**, `CloseToTray=false` termina la aplicación y `CloseToTray=true` la oculta en la bandeja (el ciclo de vida usa `OnExplicitShutdown`).

## Acerca de

La última pestaña de **Ajustes**, **Acerca de**, muestra el logo oficial, el título **QTranslateNext**, **Versión 0.8.0** y una descripción breve: una herramienta ágil de traducción de escritorio impulsada por modelos LLM compatibles con OpenAI, local y sin telemetría. El crédito es exclusivamente **Creado por FrkL81**, con un botón clicable a `https://github.com/FrkL81`; no se incluye ningún otro nombre personal.

## Icono oficial

El ejecutable, las ventanas y la bandeja usan `images/logo.ico` (16×16, 24×24, 32×32, 48×48, 64×64, 128×128 y 256×256, 32 bits). El `.png` de 861×861 también queda embebido como recurso Avalonia para usos futuros en UI.

## Datos de usuario

Todo en `%AppData%\QTranslateNext\`:

```text
settings.json        Ajustes (sin secretos)
profiles.json        Perfiles
terminology.json     Memoria terminológica (editable a mano)
prompts\             Sobrescrituras de los prompts embebidos
qtranslate.db        Historial + caché (tabla única Translations)
secrets.dat          Claves cifradas con DPAPI
```

El botón **Abrir carpeta de datos** (pestaña *Datos*) abre esta carpeta. Con `SaveTranslations=false` no se guarda historial ni caché; **Limpiar** conserva los favoritos. Para depurar o usar otra carpeta se puede definir `QTN_DATA_DIR`.

## Logs y diagnóstico

Los logs se escriben en `%AppData%\QTranslateNext\logs\app-AAAAMMDD.log` (o en `QTN_DATA_DIR\logs\` si se redefine la carpeta de datos). Cada línea incluye fecha, nivel (`INFO`, `WARN`, `ERROR`), hilo y apartment state. Se rotan por día y se conservan 7 días. **No se registra el texto traducido**: solo longitudes y hashes, ni claves ni queries de URL.

En **Ajustes → Datos** está el botón **Abrir carpeta de logs**.

Qué buscar si la ventana aparece un instante y se cierra al arrancar:

- `Manejador Dispatcher.UIThread instalado tras inicializar Avalonia` debe aparecer justo después de `OnFrameworkInitializationCompleted`. Si en su lugar aparece `PlatformNotSupportedException` en `Avalonia.Threading.Dispatcher.MainLoop`, se suscribió el dispatcher antes de tiempo (corregido en F7).

Qué buscar si "no pasa nada" al pulsar el atajo:

1. `OnFrameworkInitializationCompleted ... apartment=STA` — si aparece `MTA`, el portapapeles OLE puede colgarse.
2. `hotkeys applied success=...` y `hotkey registered ...` — si falta el atajo, está ocupado por otra aplicación.
3. `trigger received kind=TranslateSelection` — confirma que llegó el atajo.
4. `capture modifiers released=...` y `capture counterChanged=...` — si los modificadores no se sueltan o el contador no cambia, la app de origen no aceptó la copia.
5. `capture before window ... hasText=...` seguido de `window shown AFTER capture ...` — confirma que se capturó antes de quitar el foco.
6. `capture no text ...` — no había selección; se abre la ventana vacía con el mensaje *No se detectó texto seleccionado*.
7. `language detection requested confidence=...` y `translation resolved source=... target=... confidence=...` — confirman autodetección y par final, sin texto.
8. `theme applied mode=... variant=...` — tema aplicado (con `Soft` debe aparecer `variant=Soft`).
9. `official icon loaded uri=avares://QTranslateNext.App/Assets/logo.ico` — el logo oficial se cargó desde recursos.
10. `provider request GET/POST ...` y `provider response ... status=...` — URLs, códigos HTTP y duración.

Variables de diagnóstico:

```powershell
$env:QTN_MOCK = "1"          # proveedor simulado, sin red
$env:QTN_DATA_DIR = "C:\ruta\de\pruebas"
$env:QTN_LOG_SELFTEST = "1"  # escribe una excepción deliberada en el log
```

Si una excepción no controlada llega a los manejadores globales, queda registrada con `ERROR` y se muestra un aviso en la barra de estado cuando hay UI.

## Arquitectura

- `src/QTranslateNext.Core`: modelos, interfaces y lógica pura (sin UI ni E/S directa).
- `src/QTranslateNext.Infrastructure`: SQLite, JSON, proveedor OpenAI-compatible, Lingua, DPAPI y servicios Win32.
- `src/QTranslateNext.App`: Avalonia + MVVM + DI, bandeja, atajos y ventanas.
- `tests`: pruebas unitarias, de integración y contractuales.

La dependencia apunta siempre hacia el Core (contracts §1). Sin telemetría; la única salida de red es el endpoint configurado.

## Lista de pruebas manuales

1. **Traducción corta**: escribe "Hola mundo" con `auto → en`, pulsa `Ctrl+Enter`; aparece "Hello world" en streaming.
2. **Texto largo**: pega un párrafo extenso; comprueba que el texto va apareciendo y que la ventana sigue respondiendo.
3. **Cancelar**: inicia un texto largo y pulsa **Cancelar** o `Esc`; el estado pasa a *Cancelado* y no se guarda un resultado parcial.
4. **Cambio de idioma**: alterna entre `es→en`, `en→es` y un par forzado (`de→es`); el resultado respeta la selección.
5. **Detección `auto`**: con idioma principal `es`, pega texto en inglés y comprueba que traduce a `es`.
6. **Perfil Programming**: traduce código con comentarios; los identificadores y la sintaxis no se traducen.
7. **Terminología**: añade `repository → repositorio` en `terminology.json`, traduce un texto que contenga esa palabra y verifica que se usa la traducción obligatoria.
8. **Caché**: repite la misma traducción; el estado indica *Desde caché* y la respuesta aparece de forma inmediata (< 100 ms).
9. **Error de clave**: configura una clave inválida y traduce; debe aparecer un mensaje sobre clave inválida con **Reintentar**.
10. **Endpoint caído**: apunta a un puerto sin servicio; mensaje de conexión y **Reintentar**, sin bloqueo de la UI.
11. **Límite de uso (429)**: con un gateway que devuelva 429, se reintenta una vez y se muestra el mensaje si persiste.
12. **Atajo sobre selección**: selecciona texto en OpenOffice, Notepad, Chrome o Word y pulsa `Ctrl+Alt+Q`; la ventana aparece con esa selección y traduce en streaming. El portapapeles original se conserva.
13. **Modificadores pulsados**: mantén Ctrl/Alt unos instantes al pulsar el atajo; la captura espera a que se suelten y no envía `Ctrl+Alt+C`.
14. **Doble copia**: selecciona texto y pulsa `Ctrl+C` dos veces rápido; se abre la ventana con el contenido nuevo, no con el anterior.
15. **Bandeja**: cierra la ventana (X) y comprueba que el proceso sigue vivo y el atajo funciona; menú *Pausar atajos* y *Salir*.
16. **Historial**: abre el panel, busca por texto, filtra por idioma, marca un favorito, limpia y comprueba que el favorito permanece; pulsa **Usar** en una entrada y comprueba que no hay llamada al proveedor.
17. **Temas**: cambia entre Oscuro, Claro, Suave (intermedio) y Sistema; el cambio se aplica al instante y se conserva al reiniciar.
18. **Listar modelos y probar conexión**: con Ollama o FreeLLMAPI en `http://127.0.0.1:31415`, verifica ambos botones; **Probar conexión** muestra una traducción real y el modelo elegido se conserva al cerrar y reiniciar.
19. **Endpoint sin `/v1`**: configura la base sin `/v1` en un servidor que lo exija; el reintento automático funciona y el log registra la URL final.
20. **Sin selección**: pulsa `Ctrl+Alt+Q` sin seleccionar nada; la ventana se abre vacía, con el foco en el origen y el mensaje discreto *No se detectó texto seleccionado* (no usa el portapapeles antiguo).
21. **Portapapeles en Ajustes**: selecciona el contenido del campo de endpoint y usa `Ctrl+X`, `Ctrl+C` y `Ctrl+V`; la app no se congela ni se cierra. Repite en la ventana principal.
22. **Log de diagnóstico**: arranca con `QTN_LOG_SELFTEST=1` y abre la carpeta de logs desde Ajustes; comprueba `apartment=STA` y la entrada `ERROR` de prueba.
23. **Error visible**: configura una URL que devuelva 404 o 400; el mensaje incluye el código HTTP y la URL exacta, sin la clave.
24. **Auto-detección bidireccional**: deja `auto → auto`, pega texto en inglés y comprueba `Completado (en → es)`; pega texto en español y comprueba `Completado (es → en)`. Los selectores siguen en `auto`.
25. **Destino manual**: elige `fr` como destino, traduce y comprueba que el par resuelto termina en `fr`; vuelve a `auto` y comprueba que se restaura la detección.
26. **Botones y limpieza**: pulsa **Traducir**, luego **Limpiar**; origen, traducción y error quedan vacíos, el estado vuelve a *Listo* y el foco regresa al origen.
27. **Re-disparo**: inicia un texto largo, dispara el atajo con otro texto antes de que termine; solo el segundo resultado queda visible.
28. **Idiomas configurables**: añade `ja` a la lista en Ajustes, guarda y comprueba que aparece en la ventana principal y en el historial; reinicia y verifica que persiste.
29. **Ventana y bandeja**: con `NearCursor`, la ventana aparece junto al ratón dentro del monitor; activa *Minimizar a la bandeja*, minimiza y comprueba que desaparece; usa el menú *Mostrar* para recuperarla. Activa *Siempre encima* y comprueba que el botón **Fijar** queda marcado.
30. **Icono nítido**: comprueba el icono en la bandeja, la barra de tareas y el Explorador; en el log debe aparecer `official icon loaded` sin excepciones.
31. **Atajo F12**: configura `Ctrl+F12` en Ajustes, guarda y comprueba que se registra; si está ocupado, el estado muestra los errores de registro.
32. **Capturas alternas**: traduce manualmente `en → fr`, dispara `Ctrl+Alt+Q` sobre texto en español y comprueba que los combos vuelven a `auto → auto` y el par resuelto es `es → en`; repite con texto en inglés.
33. **Guardar ajustes sin vaciar combos**: con un par manual visible, guarda la geometría o cambios sin modificar idiomas; los selectores siguen con el mismo valor y no aparece `NullReferenceException` en el log.
34. **Sin recortes**: con la ventana inicial de 640 × 360, verifica que `auto` y `Standard` se leen completos, el botón **⇄** se ve nítido, el indicador de proveedor se recorta con elipsis, **Buscar** no se corta, `<` y `>` están juntos y **Copiar** sigue visible con un mensaje largo de atajo ocupado. La flecha **▾** de *Origen* no debe aparecer con fondo azul.
35. **Tema Suave**: selecciona *Suave (intermedio)*, comprueba el cambio en caliente y que el log registra `theme applied mode=Soft variant=Soft`; reinicia y verifica que persiste. Alterna con **Oscuro** y confirma que el paso a negro profundo es evidente.
36. **Migración de atajo**: arranca con un `settings.json` que tenga `Ctrl+Alt+Space`; debe cambiar a `Ctrl+Alt+W` una sola vez, con `settings migrated schema=0->2` en el log. Cambia el valor a mano, reinicia y comprueba que ya no se toca.
37. **Restaurar atajos**: en *Ajustes → Atajos*, pulsa **Restaurar por defecto**, guarda y verifica los seis valores de fábrica.
38. **Portable framework-dependent**: copia solo `publish/win-x64/QTranslateNext.App.exe` (104.623.882 bytes) a una carpeta vacía, arráncalo con `QTN_MOCK=1` y comprueba que abre, detecta idiomas y escribe logs sin DLLs ni PDBs al lado (necesita .NET 10 Desktop instalado).
39. **Inicio minimizado real**: activa *Iniciar minimizada en la bandeja*, pon `"Maximized": true` en `settings.json` y reinicia. No debe aparecer ventana alguna; el log debe mostrar `startup mode=minimized-to-tray`.
40. **Apertura tras inicio minimizado**: desde el estado anterior pulsa *Mostrar* en la bandeja, `Ctrl+Alt+W` y `Ctrl+Alt+Q`; la ventana debe abrirse a tamaño normal y en la ubicación configurada, sin geometría corrupta.
41. **Cierre con `CloseToTray=false`**: desactiva *Cerrar a la bandeja*, cierra con **X** y comprueba que el proceso termina; reactívalo y comprueba que **X** solo oculta la ventana.
42. **Reemplazar selección**: escribe texto en Bloc de notas, OpenOffice, Word o un campo editable del navegador, selecciónalo y pulsa `Ctrl+Alt+Q`; cuando termine la traducción, pulsa **Reemplazar** (o `Ctrl+Shift+Enter`). La ventana debe ocultarse, la selección debe quedar sustituida por la traducción y el portapapeles original debe conservarse. Repite cerrando la ventana de origen entre captura y reemplazo: no debe pegarse nada y debe aparecer el aviso.
43. **Geometría por sesión (valores por defecto)**: con *Recordar tamaño y posición al reiniciar* desactivado, redimensiona o maximiza la ventana, ocúltala con `Esc` y vuelve a mostrarla con `Ctrl+Alt+W`; tamaño y posición se conservan durante la sesión. Cierra la aplicación y vuelve a abrirla: debe arrancar a `640 × 360`, normal y centrada, aunque `settings.json` contuviera una geometría anterior; mover o redimensionar no debe modificar `Ui.Window`.
44. **Geometría persistente**: activa *Recordar tamaño y posición de la ventana al reiniciar* en *Ajustes → Apariencia*, guarda, mueve y redimensiona o maximiza la ventana, y reinicia. Deben restaurarse ancho, alto, posición y estado maximizado. Desactiva la opción y reinicia de nuevo: vuelve al tamaño compacto por defecto.
45. **Pestaña Acerca de**: abre *Ajustes → Acerca de* y comprueba el logo oficial, **Versión 0.8.0**, la descripción sin telemetría, **Creado por FrkL81** y que el botón abre `https://github.com/FrkL81` en el navegador predeterminado.

## Límites conocidos

- Windows es el único objetivo del MVP. La captura por `Ctrl+C` simulado puede fallar en aplicaciones elevadas (administrador) o que bloqueen la inyección de teclas; la doble copia es la alternativa robusta.
- Restaurar el portapapeles garantiza solo texto; otros formatos (imágenes, archivos) pueden perderse.
- Los hooks de teclado pasivos pueden ser detectados por algunos antivirus.
- No hay editor visual de terminología ni de prompts en el MVP: se editan archivos a mano.
- Sin OCR, sin sincronización entre dispositivos y sin alternativas/explicaciones de traducción (post-MVP).
- La detección automática usa Lingua en modo de baja precisión; textos muy cortos pueden clasificarse con baja confianza. El par resuelto siempre queda visible en la barra de estado.
- **Reemplazar** necesita que la selección siga vigente en un campo editable: no funciona en documentos de solo lectura ni si cambias de aplicación antes de pulsar. Las aplicaciones elevadas (administrador) pueden bloquear el `Ctrl+V` simulado por el aislamiento de integridad de Windows; usa un editor con el mismo nivel de privilegio.

Detalle de ejecución, desviaciones y dependencias: `docs/reportes/reporte_001.md` (MVP), `docs/reportes/reporte_002.md`, `docs/reportes/reporte_003.md`, `docs/reportes/reporte_004.md`, `docs/reportes/reporte_005.md`, `docs/reportes/reporte_006.md`, `docs/reportes/reporte_007.md` (correcciones) y `docs/reportes/reporte_008.md` (geometría configurable, versión `0.8.0` y *Acerca de*).
