using System;
using System.Runtime.InteropServices;
using Windows.UI.Xaml.Controls;

namespace Lanternfish.Visualizer
{
    /// <summary>
    /// Managed side of the GPU visualizer. Owns the native D3D11 renderer in
    /// native/XmpVisualizer (a flat UWP DLL - see Renderer.cpp's header for why the GPU work
    /// is native and why it is not a Windows Runtime Component).
    ///
    /// LIFETIME: this holds an unmanaged handle, so it is IDisposable and the owning page MUST
    /// dispose it on Unloaded - the same rule every app-lifetime subscriber in this codebase
    /// follows, except here the leak is a GPU device rather than an event handler.
    ///
    /// THREADING: every method must be called from the UI thread. The native renderer holds a
    /// single-threaded D3D11 device context and does no locking of its own.
    /// </summary>
    internal sealed class SceneRenderer : IDisposable
    {
        private const string Dll = "XmpVisualizer.dll";

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int XmpvCreate(IntPtr panelUnknown, uint width, uint height, uint constantBufferBytes, out IntPtr handle);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int XmpvSetScene(IntPtr handle, byte[] bytecode, uint byteLength);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int XmpvResize(IntPtr handle, uint width, uint height);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int XmpvRender(IntPtr handle, ref SceneConstants constants, uint constantBytes, float[] spectrum);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern void XmpvReleaseTransition(IntPtr handle);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern void XmpvSetTransitionsEnabled(IntPtr handle, [MarshalAs(UnmanagedType.Bool)] bool enabled);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern void XmpvDestroy(IntPtr handle);

        /// <summary>Band count the native side expects in every <see cref="Render"/> call. Not negotiable - it is the width of the GPU spectrum texture.</summary>
        public const int SpectrumBands = 64;

        private static readonly uint ConstantBytes = (uint)Marshal.SizeOf<SceneConstants>();

        private IntPtr _handle;

        public bool IsAlive => _handle != IntPtr.Zero;

        /// <summary>
        /// Non-null when construction failed. Callers show this rather than silently rendering
        /// nothing - a GPU that refuses to give us a device is exactly the class of failure
        /// that must not look like "the visualizer is just black today".
        /// </summary>
        public string FailureDetail { get; private set; }

        /// <summary>
        /// Which KIND of failure <see cref="FailureDetail"/> describes, as a
        /// <see cref="Core.ErrorCodes"/> constant. Null while alive.
        ///
        /// ⚠ Separate from the detail because one code covering every way the scene layer can die
        /// is not worth having. Noah, 2026-08-09, on being asked to read the detail back off the
        /// TV after the code had already been shown to him: "whats the point of the code then?" -
        /// fair, and the answer was that XMP-VIS01 identified the call site while saying nothing
        /// about which of three unrelated fixes applied. A missing framework dependency, a GPU
        /// that refuses a device, and a panel asked for its size too early are three different
        /// problems, so they are three different codes now.
        /// </summary>
        public string FailureCode { get; private set; }

        /// <summary>
        /// Binds a swap chain to <paramref name="panel"/>. The panel must already be loaded:
        /// before that it has no backing composition surface and SetSwapChain fails.
        /// </summary>
        /// <param name="pixelWidth">Render target width in the panel's effective XAML pixels.</param>
        public SceneRenderer(SwapChainPanel panel, int pixelWidth, int pixelHeight)
        {
            if (panel == null) throw new ArgumentNullException(nameof(panel));
            if (pixelWidth <= 0 || pixelHeight <= 0)
            {
                FailureDetail = "panel had no size yet";
                FailureCode = Core.ErrorCodes.SceneStartFailed;
                return;
            }

            // The one pointer that crosses into native code. GetIUnknownForObject hands out a
            // reference we own, so it is released in every path below - the native side
            // QueryInterfaces for ISwapChainPanelNative and keeps its own reference.
            IntPtr unknown = IntPtr.Zero;
            try
            {
                unknown = Marshal.GetIUnknownForObject(panel);
                int hr = XmpvCreate(unknown, (uint)pixelWidth, (uint)pixelHeight, ConstantBytes, out _handle);
                if (hr >= 0)
                {
                    BufferWidth = pixelWidth;
                    BufferHeight = pixelHeight;
                }
                if (hr < 0)
                {
                    _handle = IntPtr.Zero;
                    FailureDetail = "GPU refused a device, 0x" + hr.ToString("X8");
                    FailureCode = Core.ErrorCodes.SceneDeviceFailed;
                }
            }
            catch (DllNotFoundException)
            {
                // ⚠ THIS USED TO SAY "renderer missing from package" AND THAT WAS A GUESS BAKED
                // INTO A MESSAGE. It sent the 2026-08-09 investigation at the packaging step; the
                // DLL was in the package the whole time, verified by opening the built .msix. The
                // real cause was its DEPENDENCIES: the Debug build of XmpVisualizer.dll imports
                // the debug CRT (VCRUNTIME140D_APP / vccorlib140d_app / ucrtbased), which arrives
                // only with the Microsoft.VCLibs.140.00.Debug framework package. That package is
                // installed on the dev box and was not on the console - so the scenes rendered on
                // desktop and had NEVER once rendered on hardware. Release imports the retail CRT
                // and does not have this problem.
                //
                // So the message now reports what is actually known - the DLL would not load -
                // and names the likeliest reason as a lead rather than as a fact.
                _handle = IntPtr.Zero;
                FailureDetail = "renderer failed to load; a framework dependency is probably missing on this device";
                FailureCode = Core.ErrorCodes.SceneRendererLoadFailed;
            }
            catch (Exception ex)
            {
                _handle = IntPtr.Zero;
                FailureDetail = ex.Message;
                FailureCode = Core.ErrorCodes.SceneStartFailed;
            }
            finally
            {
                if (unknown != IntPtr.Zero) Marshal.Release(unknown);
            }
        }

        /// <summary>
        /// Swaps the active scene. <paramref name="bytecode"/> is a compiled ps_5_0 blob.
        /// On failure the CURRENT scene keeps rendering rather than the screen going black -
        /// same policy as the harness has for a failed compile.
        /// </summary>
        public bool SetScene(byte[] bytecode)
        {
            if (!IsAlive || bytecode == null || bytecode.Length == 0) return false;
            return XmpvSetScene(_handle, bytecode, (uint)bytecode.Length) >= 0;
        }

        /// <summary>
        /// The size of the buffer the GPU is ACTUALLY drawing into. Updated only when a resize
        /// really succeeded.
        ///
        /// THIS IS THE ONLY THING A SCENE'S Resolution CONSTANT MAY BE DERIVED FROM. Managed
        /// layout can change independently of a native resize, so deriving a constant from the
        /// panel would make integer-coordinate scenes address a different-sized PreviousFrame.
        /// </summary>
        public int BufferWidth { get; private set; }

        /// <summary>See <see cref="BufferWidth"/>.</summary>
        public int BufferHeight { get; private set; }

        /// <summary>Returns whether the buffer is now the requested size. A false return leaves BufferWidth/Height at the last size that really took, so the constants stay truthful rather than optimistic.</summary>
        public bool Resize(int pixelWidth, int pixelHeight)
        {
            if (!IsAlive || pixelWidth <= 0 || pixelHeight <= 0) return false;
            if (pixelWidth == BufferWidth && pixelHeight == BufferHeight) return true;

            if (XmpvResize(_handle, (uint)pixelWidth, (uint)pixelHeight) < 0) return false;

            BufferWidth = pixelWidth;
            BufferHeight = pixelHeight;
            return true;
        }

        /// <summary>Renders and presents one frame. <paramref name="spectrum"/> must be exactly <see cref="SpectrumBands"/> long.</summary>
        public void Render(ref SceneConstants constants, float[] spectrum)
        {
            if (!IsAlive) return;
            if (spectrum == null || spectrum.Length != SpectrumBands) return;
            XmpvRender(_handle, ref constants, ConstantBytes, spectrum);
        }

        /// <summary>
        /// Drops only the outgoing crossfade snapshot. The renderer, active scene, feedback,
        /// device, and swap chain remain alive. ScenePresenter calls this immediately on
        /// backgrounding so transition-only GPU memory cannot linger behind a game.
        /// </summary>
        public void ReleaseTransitionResources()
        {
            if (IsAlive) XmpvReleaseTransition(_handle);
        }

        public void SetTransitionsEnabled(bool enabled)
        {
            if (IsAlive) XmpvSetTransitionsEnabled(_handle, enabled);
        }

        public void Dispose()
        {
            if (_handle == IntPtr.Zero) return;
            XmpvDestroy(_handle);
            _handle = IntPtr.Zero;
        }
    }
}
