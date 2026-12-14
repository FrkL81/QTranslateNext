# QTranslateNext

Herramienta de escritorio para Windows que traduce texto seleccionado mediante un modelo LLM compatible con OpenAI.

## Estado

Implementación incremental del MVP (hitos H0–H9) según `spec.md` v0.4.1 y `contracts.md` v2. La documentación de diseño se encuentra en `docs/` (carpeta ignorada por git).

## Requisitos

- Windows 10/11
- .NET 10 SDK

## Compilación y ejecución

```powershell
dotnet build -c Release
dotnet test
dotnet run --project src/QTranslateNext.App
```

La documentación completa de uso y la lista de pruebas manuales se añaden en el hito H9.
