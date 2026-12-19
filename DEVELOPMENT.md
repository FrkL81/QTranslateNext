# Guía Técnica y de Desarrollo — QTranslateNext

Documentación técnica orientada a compilación, arquitectura, empaquetado portable, diagnóstico y pruebas de **QTranslateNext** (v0.8.0).

Si buscas la guía de uso diario, consulta [README.md](README.md).

---

## Requisitos técnicos

- **Sistema operativo objetivo (MVP):** Windows 10 / 11
- **SDK de desarrollo:** .NET 10 SDK (fijado en `global.json`)
- **Runtime para ejecución portable (framework-dependent):** .NET 10 Desktop Runtime (`Microsoft.WindowsDesktop.App`)
- **Pila técnica:** C# (`Nullable` habilitado), Avalonia 11 (`FluentTheme`), `CommunityToolkit.Mvvm`, `Microsoft.Extensions.DependencyInjection`, `Microsoft.Data.Sqlite`, `SearchPioneer.Lingua` (detección local en modo baja precisión), `ProtectedData` (DPAPI) y xUnit.

---

## Compilación, pruebas y ejecución local

```powershell
dotnet build -c Release
dotnet test -c Release
dotnet run --project src/QTranslateNext.App
```

### Modo simulado sin red (`QTN_MOCK`)

Permite validar streaming, cancelación y UI sin configurar un endpoint real:

```powershell
$env:QTN_MOCK = "1"
dotnet run --project src/QTranslateNext.App
```

---

## Publicación portable (archivo único)

El perfil `src/QTranslateNext.App/Properties/PublishProfiles/PortableWinX64.pubxml` genera un **ejecutable único dependiente de .NET 10 Desktop Runtime**:

```powershell
dotnet publish src/QTranslateNext.App/QTranslateNext.App.csproj -c Release -p:PublishProfile=PortableWinX64
```

- Salida: `publish/win-x64/QTranslateNext.App.exe` (~99,8 MiB, 0 DLLs ni PDBs sueltos; `publish/` está ignorado en `.gitignore`).
- `PublishTrimmed` permanece desactivado para preservar reflexión de Avalonia, Lingua y `System.Text.Json`.
- Los modelos de `SearchPioneer.Lingua` viajan incrustados en el ensamblado y se extraen una sola vez en `%TEMP%\QTranslateNext\LinguaModels`.

### Variante autocontenida (equipos sin .NET instalado)

```powershell
dotnet publish src/QTranslateNext.App/QTranslateNext.App.csproj -c Release -p:PublishProfile=PortableWinX64 --self-contained true -p:EnableCompressionInSingleFile=true
```

### Generación automatizada de releases

Para producir las tres variantes `win-x64` en `Release` con un solo comando:

```powershell
dotnet run build_QtranslateNext.cs
```

El script lee `<Version>` desde `Directory.Build.props`, ejecuta `dotnet test -c Release` antes de publicar (salvo `--skip-tests`), limpia `publish/releases/v{version}/` y genera:

- `QTranslateNext-v{version}-win-x64-self-contained-singlefile.zip`: un único `.exe` autocontenido y comprimido; no requiere .NET instalado.
- `QTranslateNext-v{version}-win-x64-dotnet10-singlefile.zip`: un único `.exe` dependiente de .NET 10 Desktop.
- `QTranslateNext-v{version}-win-x64-dotnet10-portable.zip`: contenido portable con `QTranslateNext.App.exe`, DLLs y recursos; requiere .NET 10 Desktop.

Además escribe `SHA256SUMS.txt` con los hashes SHA-256 de los tres `.zip` y muestra una tabla resumen. Opciones disponibles: `--skip-tests`, `--out <carpeta>` y `--variant <all|self-contained|dotnet-single|dotnet-portable>`.

---

## Arquitectura

La solución sigue una arquitectura limpia en tres capas donde **todas las dependencias apuntan hacia `Core`**:

```text
QTranslateNext.App (Avalonia + MVVM + DI) ──► QTranslateNext.Core ◄── QTranslateNext.Infrastructure
```

- `src/QTranslateNext.Core`: modelos `record` inmutables, `CacheKeys`, todas las interfaces (`Abstractions/`) y lógica pura (`TranslationOrchestrator`, `LanguageResolver`, `TerminologyService`, `PromptBuilder`). Sin referencias a UI, Win32 ni E/S directa.
- `src/QTranslateNext.Infrastructure`: `OpenAiCompatibleProvider` (SSE + fallback `/v1`), `SqliteTranslationStore` (tabla única `Translations` para caché + historial), repositorios JSON, `LinguaLanguageDetector`, `DpapiSecretStore`, servicios Win32 (`RegisterHotKey`, hook pasivo `WH_KEYBOARD_LL`, `SendInput`, captura/reemplazo de foco) y `FileAppLogger`.
- `src/QTranslateNext.App`: vistas AXAML, ViewModels, `TrayIcon`, gestión de temas (`Dark`, `Light`, `Soft`, `System`), posicionamiento y *composition root*.
- `tests/`: pruebas unitarias, de integración (SQLite/HTTP simulado/DPAPI) y contractuales de arquitectura.

### Versionado

Centralizado en `Directory.Build.props` (`<Version>0.8.0</Version>`). Hasta alcanzar `1.0.0` se sigue versionado incremental `0.x.y` reflejado en los ensamblados y en el log de arranque.

---

## Datos de usuario

Ubicación por defecto: `%AppData%\QTranslateNext\` (redirigible mediante `QTN_DATA_DIR`).

```text
settings.json        Ajustes de usuario (SchemaVersion=2, sin secretos)
profiles.json        Definición de perfiles
terminology.json     Memoria terminológica local
prompts\             Sobrescrituras de los prompts embebidos (.md)
qtranslate.db        SQLite (tabla única Translations)
secrets.dat          Claves API cifradas con DPAPI (ámbito usuario)
logs\                Logs diarios (app-AAAAMMDD.log)
```

---

## Logs y diagnóstico

Los logs se escriben en `%AppData%\QTranslateNext\logs\app-AAAAMMDD.log`, rotan diariamente y conservan 7 días. **Nunca registran el texto original ni el traducido** (solo longitudes y hashes SHA-256 truncados, ni claves ni queries de URL).

### Variables de diagnóstico

```powershell
$env:QTN_MOCK = "1"                  # Proveedor simulado sin red
$env:QTN_DATA_DIR = "C:\ruta\test"   # Carpeta de datos alternativa
$env:QTN_LOG_SELFTEST = "1"          # Registra una excepción de prueba en el log
```

### Puntos clave a revisar en el log

- `OnFrameworkInitializationCompleted ... apartment=STA`: confirma hilo de UI en STA (evita cuelgues OLE del portapapeles).
- `Manejador Dispatcher.UIThread instalado tras inicializar Avalonia`: confirma orden seguro de suscripción.
- `hotkeys applied success=...` y `hotkey registered ...`: verifica atajos registrados o conflictos con otras apps.
- `capture before window ...` seguido de `window shown AFTER capture ...`: confirma captura antes de tomar foco.
- `language detection requested` y `translation resolved source=... target=...`: par resuelto sin exponer contenido.
- `theme applied mode=... variant=...` y `startup mode=...`: tema activo y modo de inicio (`normal` / `minimized-to-tray`).
- `provider request` / `provider response ... status=...`: URLs finales (con/sin `/v1`) y latencias HTTP.

---

## Límites conocidos

- **Solo Windows 10/11 en el MVP:** Los atajos globales, captura y reemplazo dependen de Win32.
- **Aplicaciones elevadas (Administrador):** Por el aislamiento UIPI de Windows, `SendInput` (`Ctrl+C` / `Ctrl+V`) no interactúa con procesos elevados si QTranslateNext corre con privilegios normales (la doble copia es la vía alternativa).
- **Reemplazar selección:** Requiere que la selección original siga activa en un campo editable y que el editor acepte recuperar el foco en ≤ 300 ms; si no, aborta sin enviar `Ctrl+V`.
- **Restauración de portapapeles:** Garantiza solo texto plano; otros formatos (imágenes, archivos) pueden perderse durante una captura o reemplazo.
- **Antivirus:** Un hook pasivo de teclado (`WH_KEYBOARD_LL` para doble copia) puede generar falsos positivos en heurísticas estrictas.

---

## Batería de pruebas manuales

<details>
<summary>Desplegar lista completa de verificación manual (45 casos)</summary>

1. **Traducción corta**: escribe "Hola mundo" con `auto → en`, pulsa `Ctrl+Enter`; aparece "Hello world" en streaming.
2. **Texto largo**: pega un párrafo extenso; comprueba streaming fluido sin bloqueo de UI.
3. **Cancelar**: inicia un texto largo y pulsa **Cancelar** o `Esc`; pasa a *Cancelado* sin guardar parciales.
4. **Cambio de idioma**: alterna entre `es→en`, `en→es` y un par forzado (`de→es`).
5. **Detección `auto`**: con principal `es`, pega inglés y comprueba traducción a `es`.
6. **Perfil Programming**: traduce código con comentarios; identificadores y sintaxis no se traducen.
7. **Terminología**: añade `repository → repositorio` en `terminology.json` y verifica su aplicación obligatoria.
8. **Caché**: repite la misma traducción; estado *Desde caché* en < 100 ms.
9. **Error de clave**: clave inválida muestra mensaje claro con **Reintentar**.
10. **Endpoint caído**: puerto sin servicio muestra error de conexión sin congelar UI.
11. **Límite de uso (429)**: reintento automático y mensaje claro si persiste.
12. **Atajo sobre selección**: `Ctrl+Alt+Q` en OpenOffice, Notepad, Chrome o Word; captura, traduce y conserva portapapeles.
13. **Modificadores pulsados**: mantén Ctrl/Alt unos instantes tras `Ctrl+Alt+Q`; espera a soltarlos antes de copiar.
14. **Doble copia**: `Ctrl+C` dos veces rápido abre la ventana con el texto nuevo.
15. **Bandeja**: cerrar con `X` mantiene el proceso en bandeja; prueba *Pausar atajos* y *Salir*.
16. **Historial**: busca, filtra por idioma, marca favorito, limpia conservando favoritos y reutiliza con **Usar** sin red.
17. **Temas**: alterna Oscuro, Claro, Suave y Sistema al instante y tras reiniciar.
18. **Listar modelos y probar conexión**: verifica ambos botones; el modelo persiste tras reiniciar.
19. **Endpoint sin `/v1`**: comprueba reintento automático a `/v1` y registro en log.
20. **Sin selección**: `Ctrl+Alt+Q` sin selección abre ventana vacía con foco en origen y aviso discreto.
21. **Portapapeles en Ajustes y ventana**: `Ctrl+X`, `Ctrl+C`, `Ctrl+V` sin bloqueos ni cierres.
22. **Log de diagnóstico**: `QTN_LOG_SELFTEST=1` registra `apartment=STA` y el `ERROR` de prueba.
23. **Error visible**: HTTP 404/400 muestra código HTTP y URL exacta sin clave API.
24. **Auto-detección bidireccional**: `auto → auto` resuelve `en → es` y `es → en` manteniendo `auto` en combos.
25. **Destino manual**: forzar `fr` y volver luego a `auto`.
26. **Botones y limpieza**: **Traducir** y **Limpiar** dejan origen/traducción/error vacíos y devuelven foco.
27. **Re-disparo**: nueva captura mientras traduce cancela la anterior y procesa la nueva.
28. **Idiomas configurables**: añade `ja` en Ajustes, guarda y verifica en ventana e historial.
29. **Ventana y bandeja**: `NearCursor` dentro del monitor, *Minimizar a bandeja* y *Siempre encima*.
30. **Icono nítido**: barra de tareas, Explorador, ventanas y bandeja sin errores en log.
31. **Atajo F12**: configurar `Ctrl+F12` y confirmar registro o aviso si está ocupado.
32. **Capturas alternas**: tras `en → fr` manual, `Ctrl+Alt+Q` restablece `auto → auto`.
33. **Guardar ajustes sin vaciar combos**: los selectores mantienen su valor sin `NullReferenceException`.
34. **Sin recortes**: a `640 × 360`, todos los controles y botones (incluidos *Buscar*, *Copiar*, *Reemplazar* y `⇄`) se ven completos.
35. **Tema Suave**: `theme applied mode=Soft variant=Soft` y contraste claro frente a **Oscuro** profundo.
36. **Migración de atajo**: `settings.json` legado con `Ctrl+Alt+Space` migra una vez a `Ctrl+Alt+W` (`schema=0->2`).
37. **Restaurar atajos**: botón *Restaurar por defecto* restablece los 6 valores de fábrica.
38. **Portable aislado**: `QTranslateNext.App.exe` en carpeta vacía arranca con .NET 10 Desktop sin DLLs al lado.
39. **Inicio minimizado real**: arranca oculto en bandeja incluso con `"Maximized": true` previo (`startup mode=minimized-to-tray`).
40. **Apertura tras inicio minimizado**: *Mostrar*, `Ctrl+Alt+W` o `Ctrl+Alt+Q` abren en tamaño normal.
41. **Cierre con `CloseToTray=false`**: cerrar con `X` finaliza el proceso.
42. **Reemplazar selección**: en Notepad/OpenOffice/Word/navegador, `Ctrl+Alt+Q` → **Reemplazar** (`Ctrl+Shift+Enter`) oculta ventana, pega traducción y conserva portapapeles; con editor cerrado no pega y avisa.
43. **Geometría por sesión**: con *Recordar tamaño...* desactivado, conserva cambios en la sesión pero reinicia a `640 × 360` normal.
44. **Geometría persistente**: con *Recordar tamaño...* activado, persiste tamaño, posición y maximizado entre reinicios.
45. **Pestaña Acerca de**: muestra logo, **Versión 0.8.0**, **Creado por FrkL81** y abre `https://github.com/FrkL81`.

</details>
