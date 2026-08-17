# Lanternfish Visualizer Preview

This is a separate Windows desktop preview for the HLSL scenes. It is deliberately not part of
the UWP/Xbox project: it compiles shaders at runtime with `D3DCompile`, captures the PC's output
audio through WASAPI loopback, and uses the same scene constant-buffer layout and DSP pipeline as
the app.

## Run from the repo

```powershell
dotnet run --project .\VisualizerDesktop\VisualizerDesktop.csproj -- .\XboxMusicPlayer\Visualizer\Scenes\debug-kinetic-drum.hlsl
```

You can also start it without an argument and choose a shader in the file picker. While it is
running:

- `O` opens another `.hlsl` file.
- `Left` / `Right` switches between shaders in the active folder.
- `P` pauses scene time while audio capture continues.
- `F11` toggles fullscreen.
- Drag an `.hlsl` file onto the window to open it.

The active shader and `_common.hlsli` hot-reload when saved. The preview listens to the default
Windows render device, so audio playing from any application drives the scene.

## Double-click an HLSL file

Publish the preview, then register the per-user file association once:

```powershell
dotnet publish .\VisualizerDesktop\VisualizerDesktop.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
powershell -ExecutionPolicy Bypass -File .\VisualizerDesktop\Install-FileAssociation.ps1
```

After that, double-clicking an `.hlsl` file opens it in the preview. The registration is stored
under the current user's profile and does not modify the UWP package or require administrator
rights. The script expects the publish output at
`VisualizerDesktop\bin\Release\net10.0-windows\win-x64\publish`.

This is intentionally a preview foundation rather than a product installer. A future standalone
download can replace the registration script with a proper installer and ship a copied `Scenes`
folder beside the executable.
