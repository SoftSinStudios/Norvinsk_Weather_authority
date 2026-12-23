using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using BepInEx.Logging;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using JBooth.MicroSplat;
using JBooth.MicroSplat.EFT;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UObject = UnityEngine.Object;


namespace SoftSin.SeasonSelector.Biomes;

internal static class BiomeFiles
{
    public static string AssetDirectory => Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location)!, "SeasonTextures");

    public static byte[] ReadVerified(string path, long offset, int count, string sha)
    {
        var data = new byte[count];
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (offset < 0 || file.Length - offset < count)
            throw new InvalidDataException($"Native texture data unavailable: {Path.GetFileName(path)}.");
        file.Position = offset;
        file.ReadExactly(data);
        if (!Convert.ToHexString(SHA256.HashData(data)).Equals(sha, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Texture hash mismatch: {Path.GetFileName(path)} at {offset}.");
        return data;
    }

    public static string GetHash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public static Texture2DArray CreateArray(Texture2DArray reference, byte[] bytes, string name,
        int width, int layers, int mips, int sliceBytes)
    {
        if (reference.width != width || reference.height != width || reference.depth != layers ||
            reference.mipmapCount != mips || bytes.Length != layers * sliceBytes)
            throw new InvalidOperationException($"Incompatible native reference layout for {name}.");

        // Staged GPU copy was verified in the live Winter terrain test.
        // Direct Texture2DArray.SetPixelDataImpl is stripped in this EFT build.
        var array=AllocateArray(reference,name,width,layers,mips);
        var staging=new List<Texture2D>();
        try
        {
            array.Apply(false,true);
            var pin=GCHandle.Alloc(bytes,GCHandleType.Pinned);
            try
            {
                for(int slice=0;slice<layers;slice++)
                {
                    var texture=new Texture2D(width,width,reference.format,mips,!reference.graphicsFormat.ToString().Contains("SRGB",StringComparison.OrdinalIgnoreCase));
                    if(texture==null)throw new InvalidOperationException("Could not allocate staging texture.");
                    staging.Add(texture);
                    if(texture.graphicsFormat!=array.graphicsFormat || texture.mipmapCount!=mips)
                        throw new InvalidOperationException("Staging texture layout differs from array.");
                    texture.LoadRawTextureData(IntPtr.Add(pin.AddrOfPinnedObject(),slice*sliceBytes),sliceBytes);
                    texture.Apply(false,true);
                    for(int mip=0;mip<mips;mip++)
                        Graphics.CopyTexture(texture,0,mip,array,slice,mip);
                }
            }
            finally{pin.Free();}
            return array;
        }
        catch
        {
            UObject.Destroy(array);
            throw;
        }
        finally
        {
            foreach(var texture in staging)
                if(texture!=null)UObject.Destroy(texture);
        }
    }

    private static Texture2DArray AllocateArray(Texture2DArray reference,string name,int width,int layers,int mips)
    {
        var array=new Texture2DArray(width,width,layers,reference.graphicsFormat,TextureCreationFlags.MipChain,mips);
        if(array==null)throw new InvalidOperationException("Could not allocate native texture array.");
        try
        {
            array.name=name;
            array.filterMode=reference.filterMode;
            array.wrapMode=reference.wrapMode;
            array.anisoLevel=reference.anisoLevel;
            array.mipMapBias=reference.mipMapBias;
            // The ignoreMipmapLimit setter is stripped in this EFT build. The
            // correct dimensions are already chosen from native texture quality.
            if(array.graphicsFormat!=reference.graphicsFormat || array.mipmapCount!=mips ||
                array.depth!=layers || array.width!=width)
                throw new InvalidOperationException($"Unity texture array format mismatch: {name}");
            return array;
        }
        catch
        {
            UObject.Destroy(array);
            throw;
        }
    }
}
