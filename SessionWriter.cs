using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
namespace Ayana;

// Preserve the existing DPAPI-protected JSON format, including .ayana backups.
// The writer owns the rented storage only while serializing a single snapshot.
internal sealed class SessionWriter : IBufferWriter<byte>, IDisposable
{
    byte[] bytes;
    int length;

    SessionWriter(int estimate)=>bytes=ArrayPool<byte>.Shared.Rent(estimate);
    public void Advance(int count){
        if(count<0||count>bytes.Length-length)throw new ArgumentOutOfRangeException(nameof(count));
        length+=count;
    }
    public Memory<byte> GetMemory(int sizeHint=0){
        int need=checked(length+Math.Max(sizeHint,1));
        if(need>bytes.Length){
            var next=ArrayPool<byte>.Shared.Rent(need);
            bytes.AsSpan(0,length).CopyTo(next);
            ArrayPool<byte>.Shared.Return(bytes,clearArray:true);
            bytes=next;
        }
        return bytes.AsMemory(length);
    }
    public Span<byte> GetSpan(int sizeHint=0)=>GetMemory(sizeHint).Span;
    public void Dispose(){
        if(bytes.Length==0)return;
        ArrayPool<byte>.Shared.Return(bytes,clearArray:true);
        bytes=[];length=0;
    }

    internal static void Save(Model session,string path){
        // Use the amount of embedded image data as a hint without opening an old file.
        int estimate=16384;
        foreach(var picture in session.QuickArt.Values)estimate=checked(estimate+picture.Length);
        using var buffer=new SessionWriter(estimate);
        using(var json=new Utf8JsonWriter(buffer))JsonSerializer.Serialize(json,session,Program.Json);
        var input=buffer.bytes.AsSpan(0,buffer.length);
        const DataProtectionScope scope=DataProtectionScope.CurrentUser;
        var output=ArrayPool<byte>.Shared.Rent(checked(input.Length+1024));
        try{
            if(ProtectedData.TryProtect(input,scope,output,out int written,default)){
                using(var file=new FileStream(path+".tmp",FileMode.Create,FileAccess.Write,FileShare.None))
                    file.Write(output.AsSpan(0,written));
                File.Move(path+".tmp",path,true);
            }else{
                // DPAPI's overhead depends on the system configuration.
                Program.Atomic(path,ProtectedData.Protect(input,scope,ReadOnlySpan<byte>.Empty));
            }
        }finally{ArrayPool<byte>.Shared.Return(output,clearArray:true);}
    }
}
