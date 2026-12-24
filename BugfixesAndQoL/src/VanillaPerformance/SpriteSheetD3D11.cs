using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace BugfixesAndQoL.VanillaPerformance
{
    // The device and adapter belong to Unity's source texture. No additional device or CPU texture is created.
    internal sealed class SpriteSheetD3D11 : IDisposable
    {
        private static readonly Guid DxgiDevice = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        private static readonly Guid DxgiAdapter3 = new Guid("645967a4-1392-4310-a798-8053ce3e93fd");
        private readonly IntPtr device;
        private readonly IntPtr adapter;
        private readonly CreateTexture2D createTexture;
        private readonly QueryVideoMemoryInfo queryMemory;

        private SpriteSheetD3D11(IntPtr device, IntPtr adapter)
        {
            this.device = device;
            this.adapter = adapter;
            createTexture = Method<CreateTexture2D>(device, 5);
            queryMemory = Method<QueryVideoMemoryInfo>(adapter, 14);
        }

        internal static SpriteSheetD3D11 Open(Texture2D sample)
        {
            IntPtr resource = sample.GetNativeTexturePtr();
            if (resource == IntPtr.Zero) throw new InvalidOperationException("No D3D11 source texture.");
            // ID3D11DeviceChild::GetDevice returns an owned reference.
            Method<GetDevice>(resource, 3)(resource, out IntPtr device);
            IntPtr dxgi = IntPtr.Zero, adapter = IntPtr.Zero, adapter3 = IntPtr.Zero;
            try
            {
                if (device == IntPtr.Zero) throw new InvalidOperationException("No Unity D3D11 device.");
                Guid iid = DxgiDevice;
                Check(Marshal.QueryInterface(device, ref iid, out dxgi), "IDXGIDevice");
                Check(Method<GetAdapter>(dxgi, 7)(dxgi, out adapter), "IDXGIDevice.GetAdapter");
                iid = DxgiAdapter3;
                Check(Marshal.QueryInterface(adapter, ref iid, out adapter3), "IDXGIAdapter3");
                var result = new SpriteSheetD3D11(device, adapter3);
                device = adapter3 = IntPtr.Zero;
                return result;
            }
            finally
            {
                Release(adapter3);
                Release(adapter);
                Release(dxgi);
                Release(device);
            }
        }

        internal ulong GetGraphicsMemoryAvailable()
        {
            // Node zero, DXGI_MEMORY_SEGMENT_GROUP_LOCAL. Budget and usage apply to this process.
            Check(queryMemory(adapter, 0, 0, out VideoMemoryInfo gpu), "IDXGIAdapter3.QueryVideoMemoryInfo");
            if (gpu.Budget == 0) throw new InvalidOperationException("DXGI did not report a local graphics budget.");
            return SpriteSheetMemoryBudget.Available(gpu.Budget, gpu.CurrentUsage);
        }

        internal IntPtr Allocate(GraphicsFormat format, int width, int height)
        {
            var desc = new TextureDescription
            {
                Width = (uint)width,
                Height = (uint)height,
                MipLevels = 1,
                ArraySize = 1,
                Format = DxgiFormat(format),
                SampleCount = 1,
                // D3D11_USAGE_DEFAULT, D3D11_BIND_SHADER_RESOURCE, no CPU access or initial data.
                BindFlags = 8,
            };
            if (desc.Format == 0) throw new InvalidOperationException("Unsupported D3D11 atlas format: " + format);
            Check(createTexture(device, ref desc, IntPtr.Zero, out IntPtr texture), "ID3D11Device.CreateTexture2D");
            return texture;
        }

        internal static uint DxgiFormat(GraphicsFormat format)
        {
            // Typed DXGI formats in dxgiformat.h. Preserve the source's compression and color space.
            switch (format)
            {
                case GraphicsFormat.R8_UNorm: return 61;
                case GraphicsFormat.R8G8_UNorm: return 49;
                case GraphicsFormat.R8G8B8A8_UNorm: return 28;
                case GraphicsFormat.R8G8B8A8_SRGB: return 29;
                case GraphicsFormat.B8G8R8A8_UNorm: return 87;
                case GraphicsFormat.B8G8R8A8_SRGB: return 91;
                case GraphicsFormat.RGBA_DXT1_UNorm: return 71;
                case GraphicsFormat.RGBA_DXT1_SRGB: return 72;
                case GraphicsFormat.RGBA_DXT3_UNorm: return 74;
                case GraphicsFormat.RGBA_DXT3_SRGB: return 75;
                case GraphicsFormat.RGBA_DXT5_UNorm: return 77;
                case GraphicsFormat.RGBA_DXT5_SRGB: return 78;
                case GraphicsFormat.R_BC4_UNorm: return 80;
                case GraphicsFormat.R_BC4_SNorm: return 81;
                case GraphicsFormat.RG_BC5_UNorm: return 83;
                case GraphicsFormat.RG_BC5_SNorm: return 84;
                case GraphicsFormat.RGB_BC6H_UFloat: return 95;
                case GraphicsFormat.RGB_BC6H_SFloat: return 96;
                case GraphicsFormat.RGBA_BC7_UNorm: return 98;
                case GraphicsFormat.RGBA_BC7_SRGB: return 99;
                default: return 0;
            }
        }

        private static T Method<T>(IntPtr instance, int slot) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));

        private static void Check(int result, string operation)
        {
            if (result < 0) throw new InvalidOperationException(operation + " failed (0x" + result.ToString("X8") + ").");
        }

        internal static void Release(IntPtr pointer)
        {
            if (pointer != IntPtr.Zero) Marshal.Release(pointer);
        }

        public void Dispose()
        {
            Release(adapter);
            Release(device);
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void GetDevice(IntPtr resource, out IntPtr device);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetAdapter(IntPtr device, out IntPtr adapter);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int QueryVideoMemoryInfo(IntPtr adapter, uint node, int group, out VideoMemoryInfo info);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateTexture2D(IntPtr device, ref TextureDescription desc, IntPtr data, out IntPtr texture);

        [StructLayout(LayoutKind.Sequential)]
        private struct VideoMemoryInfo
        {
            internal ulong Budget, CurrentUsage, AvailableForReservation, CurrentReservation;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TextureDescription
        {
            internal uint Width, Height, MipLevels, ArraySize, Format;
            internal uint SampleCount, SampleQuality;
            internal uint Usage, BindFlags, CPUAccessFlags, MiscFlags;
        }
    }
}
