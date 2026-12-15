<p align="center">
  <img src="docs/icon.png" width="128" alt="Icono de Actualizador">
</p>

# Actualizador (AppUpdater)

App de escritorio para Windows (C# + WinUI 3) que detecta las apps instaladas,
muestra la versión instalada frente a la disponible y las actualiza con **winget**,
con un diseño oscuro y minimalista estilo Apple TV.

![Captura de Actualizador](docs/screenshot.png)

## Requisitos

- Windows 10 (1809) o Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- winget ("Instalador de aplicación" / App Installer de Microsoft Store). Pruébalo con `winget --version`.
- Opcional: Visual Studio 2022 con la carga de trabajo **"Desarrollo de aplicaciones WinUI"**.

## Ejecutar

```powershell
cd C:\Users\Usuario\Projects\AppUpdater
dotnet run
```

O abre `AppUpdater.csproj` en Visual Studio y presiona F5.

## Generar el .exe

```powershell
dotnet publish -c Release
```

El ejecutable queda en `bin\Release\net8.0-windows10.0.19041.0\win-x64\publish\AppUpdater.exe`.

## Cómo funciona

| Qué | Cómo |
| --- | --- |
| Detectar apps | `winget export` (ids completos) + `winget list` (nombre, versión instalada y disponible) |
| Descripción y novedades | `winget show --id <id> --exact`, al abrir la ficha de una app |
| Actualizar | `winget upgrade --id <id> --exact --silent`, con la barra de progreso leída de la salida de winget |
| Omitir versión | Se guarda en `%LOCALAPPDATA%\AppUpdater\omitidas.json`; si sale una versión más nueva vuelve a aparecer |

Notas:

- Las apps que no están en ningún catálogo de winget aparecen en **Instaladas**, pero no se pueden actualizar desde aquí.
- Algunos instaladores piden permisos de administrador: Windows mostrará el aviso de UAC.
- Los íconos son, por ahora, un degradado con la inicial de cada app.

## Estructura

```
App.xaml                 Estilos (colores, botones, tarjetas)
MainWindow.xaml          Ventana con barra de título integrada
Views/HomePage.xaml      Inicio: Actualizaciones / Instaladas
Views/DetailPage.xaml    Ficha de la app con versiones y botón Actualizar
Models/AppItem.cs        Datos de cada app
Services/WingetService.cs Llamadas a winget y lectura de su salida
Services/AppStore.cs     Estado compartido, actualizar y omitir
```
