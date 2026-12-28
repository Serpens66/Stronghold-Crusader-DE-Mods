using System;
using System.IO;
using System.Collections.Generic;

namespace AIVParser.Core
{
    internal sealed class AivJsonLoadResult
    {
        internal readonly AivJsonDocument Document;
        internal readonly IReadOnlyList<AivDiagnostic> Diagnostics;
        internal AivJsonLoadResult(AivJsonDocument document,IReadOnlyList<AivDiagnostic> diagnostics)
        { Document=document; Diagnostics=diagnostics; }
    }

    // Shared.DependencyFreeJson is also the only reader on the analysis worker.
    internal static class AivJsonFileLoader
    {
        internal static bool IsPlanFile(string path)
        {
            var file = new Shared.RuntimeFiles.Metadata(path);
            if (!file.Exists || file.Length > 8*1024*1024 || (file.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            using (var stream = Shared.RuntimeFiles.OpenRead(path))
                return !(stream.ReadByte() == 'P' && stream.ReadByte() == 'K');
        }
        internal static AivJsonLoadResult Load(string path)
        {
            if(!IsPlanFile(path))throw new InvalidDataException("AIV format");
            return LoadText(Shared.RuntimeFiles.ReadAllText(path),path);
        }
        internal static AivJsonLoadResult LoadText(string text,string source)
        {
            var local=VanillaQoL.AivJsonReader.Parse(text);
            if(local.frames==null)throw new InvalidDataException("Missing frames");
            return new AivJsonLoadResult(new AivJsonDocument {
                pauseDelayAmount=local.pauseDelayAmount,
                frames=local.frames.ConvertAll(f=>new AivJsonFrame{
                    itemType=f.itemType,tilePositionOfsets=f.tilePositionOfsets,shouldPause=f.shouldPause}),
                miscItems=local.miscItems?.ConvertAll(i=>new AivJsonMiscItem{
                    itemType=i.itemType,positionOfset=i.positionOfset,number=i.number})??new List<AivJsonMiscItem>()
            },Array.Empty<AivDiagnostic>());
        }
    }
}
