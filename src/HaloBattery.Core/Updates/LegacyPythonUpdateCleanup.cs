using System.Text.Json.Nodes;
using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace HaloBattery.Core.Updates;

/// <summary>
/// Migration bridge for the canonical v1.18.0 ZIP updater's terminal receipt.
/// Source: v1.18.0 halo/updates.py swap_files, _read_update_state and _owns_staging.
/// Only the verified transaction authorizes the exact legacy trees. App cleanup
/// failures retain verification anchors; staging is best effort after retirement
/// of the committed journal, so a locked runner cannot strand recovery state.
/// </summary>
internal static partial class LegacyPythonUpdateCleanup
{
    private const string StageMarker = ".halobattery-stage.json";
    private static readonly string[] JournalKeys = ["schema","state","backups","files","exe_sha256","staging","stage_token"];
    private static readonly string[] MarkerKeys = ["schema","owner","root","token","files","backups","installed_exe_sha256","rollback_exe_sha256"];

    internal static async Task<bool> TryCleanupAsync(UpdateRuntimeContext context,JsonObject record,string journal,
        Func<UpdateCleanupResult,CancellationToken,Task<bool>>? commit,CancellationToken token)
    {
        if(!context.AllowInstall||!ExactKeys(record,JournalKeys)||!SchemaOne(record)||Text(record,"state") is not ("installed" or "pending"))return false;
        if(new FileInfo(journal).Length>65536)return false;
        byte[] originalJournal=File.ReadAllBytes(journal);
        if(JsonNode.Parse(originalJournal) is not JsonObject persisted)return false;
        if(!JsonNode.DeepEquals(record,persisted))
        {
            if(!PendingBecameInstalled(record,persisted))return false;
            record=persisted;
        }
        string app=UpdateCommandLine.NormalizePath(context.ApplicationDirectory);
        string exe=UpdateCommandLine.NormalizePath(context.ExecutablePath);
        if(!SamePath(exe,Path.Combine(app,"HaloBattery.exe"))||!SamePath(journal,Path.Combine(app,WindowsUpdateInstaller.JournalName)))return false;
        using var appOwner=DirectoryLease.Pin(app);
        string profile=UpdateCommandLine.NormalizePath(context.DataDirectory);
        string? identity=Text(record,"stage_token"),installedHash=Text(record,"exe_sha256");
        if(identity is null||identity.Length!=32||!identity.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f')||!Digest(installedHash))return false;
        if(!Names(record["files"],out var files)||!files.Contains("HaloBattery.exe",StringComparer.Ordinal)||
            !Names(record["backups"],out var backups)||backups.Length!=1||backups[0]!="HaloBattery.exe")return false;
        // Standard 1.18 download() always unpacks HaloBattery-update/new. Refuse
        // custom, ambiguous or older layouts instead of guessing cleanup ownership.
        if(!Strings(record["staging"],out var stages)||stages.Length!=2)return false;
        if(!Path.IsPathFullyQualified(stages[0])||!Path.IsPathFullyQualified(stages[1]))return false;
        string stage=UpdateCommandLine.NormalizePath(stages[0]);
        string payload=UpdateCommandLine.NormalizePath(stages[1]);
        if(!Path.GetFileName(stage).Equals("HaloBattery-update",StringComparison.OrdinalIgnoreCase)||
            !Path.IsPathFullyQualified(context.StagingDirectory)||!SamePath(stage,context.StagingDirectory)||!SamePath(payload,Path.Combine(stage,"new")))return false;
        if(Overlaps(stage,app)||Overlaps(stage,profile))return false;
        // Keep the independently verified staging root from being replaced by
        // an ordinary (non-reparse) directory before cleanup, even across awaits.
        using var stageOwner=DirectoryLease.Pin(stage);
        foreach(string path in new[]{app,exe,journal,stage,payload})UpdatePathSafety.RequireNoReparse(path);
        if(!File.Exists(exe)||!WindowsUpdateInstaller.Hash(exe).Equals(installedHash,StringComparison.OrdinalIgnoreCase))return false;
        foreach(string name in files)
        {
            string target=UpdatePathSafety.Child(app,name);
            UpdatePathSafety.RequireNoReparse(target);
            if(!File.Exists(target)&&!Directory.Exists(target))return false;
        }
        string markerPath=Path.Combine(stage,StageMarker),stagedExe=Path.Combine(payload,"HaloBattery.exe");
        UpdatePathSafety.RequireNoReparse(markerPath);UpdatePathSafety.RequireNoReparse(stagedExe);
        if(!File.Exists(markerPath)||new FileInfo(markerPath).Length>65536||!File.Exists(stagedExe))return false;
        byte[] originalMarker=File.ReadAllBytes(markerPath);
        if(JsonNode.Parse(originalMarker) is not JsonObject marker||!ExactKeys(marker,MarkerKeys)||!SchemaOne(marker))return false;
        if(!SamePath(Text(marker,"owner"),app)||!SamePath(Text(marker,"root"),stage)||Text(marker,"token")!=identity)return false;
        if(!Strings(marker["files"],out var markerFiles)||!markerFiles.SequenceEqual(files,StringComparer.Ordinal)||
            !Strings(marker["backups"],out var markerBackups)||!markerBackups.SequenceEqual(backups,StringComparer.Ordinal))return false;
        string? markerHash=Text(marker,"installed_exe_sha256"),rollbackHash=Text(marker,"rollback_exe_sha256");
        if(!Digest(markerHash)||!Digest(rollbackHash)||!markerHash!.Equals(installedHash,StringComparison.OrdinalIgnoreCase)||
            !WindowsUpdateInstaller.Hash(stagedExe).Equals(installedHash,StringComparison.OrdinalIgnoreCase))return false;
        string old=Path.Combine(app,"HaloBattery.exe.old");
        UpdatePathSafety.RequireNoReparse(old);
        if(Directory.Exists(old))return false;
        if(File.Exists(old)&&!WindowsUpdateInstaller.Hash(old).Equals(rollbackHash,StringComparison.OrdinalIgnoreCase))return false;
        if(Text(record,"state")=="pending")
        {
            // The 1.18 runner starts this native executable BEFORE publishing its
            // terminal receipt. Wait only for that exact verified transaction's
            // pending -> installed transition; never treat pending as permission.
            var terminal=await WaitForInstalledAsync(journal,record,token).ConfigureAwait(false);
            if(terminal is null)return false;
            originalJournal=terminal;
        }
        token.ThrowIfCancellationRequested();
        string[] legacyTrees=[Path.Combine(app,"_internal"),Path.Combine(app,"_internal.old")];
        // A profile can itself be portable or nested under an unexpected folder.
        // Never infer ownership of user data from the legacy folder name alone.
        if(legacyTrees.Any(path=>SamePath(path,profile)||profile.StartsWith(Prefix(path),StringComparison.OrdinalIgnoreCase)))return false;
        foreach(string root in legacyTrees.Append(stage))InspectTree(root,token);
        // Re-read independent evidence immediately before the only deletion.
        if(!File.ReadAllBytes(journal).AsSpan().SequenceEqual(originalJournal)||
            !File.ReadAllBytes(markerPath).AsSpan().SequenceEqual(originalMarker)||
            !WindowsUpdateInstaller.Hash(exe).Equals(installedHash,StringComparison.OrdinalIgnoreCase)||
            !WindowsUpdateInstaller.Hash(stagedExe).Equals(installedHash,StringComparison.OrdinalIgnoreCase))return false;
        UpdatePathSafety.RequireNoReparse(old);
        if(File.Exists(old))
        {
            if(!WindowsUpdateInstaller.Hash(old).Equals(rollbackHash,StringComparison.OrdinalIgnoreCase))return false;
            if(!await RetryAsync(()=>
            {
                using var parents=DirectoryLease.Pin(Path.GetDirectoryName(old)!);
                UpdatePathSafety.RequireNoReparse(old);
                if(File.Exists(old)&&!WindowsUpdateInstaller.Hash(old).Equals(rollbackHash,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Legacy backup changed before deletion.");
                File.Delete(old);
            },token).ConfigureAwait(false))return false;
        }
        // A failed durable profile commit keeps the app receipt. Re-entry can
        // verify the still-owned staged bytes even after the backup was removed.
        if(commit is not null&&!await commit(new("installed",stage),token).ConfigureAwait(false))return false;
        token.ThrowIfCancellationRequested();
        bool EvidenceMatches()
        {
            foreach(string path in new[]{exe,journal,markerPath,stagedExe})UpdatePathSafety.RequireNoReparse(path);
            return File.ReadAllBytes(journal).AsSpan().SequenceEqual(originalJournal)&&
                File.ReadAllBytes(markerPath).AsSpan().SequenceEqual(originalMarker)&&
                WindowsUpdateInstaller.Hash(exe).Equals(installedHash,StringComparison.OrdinalIgnoreCase)&&
                WindowsUpdateInstaller.Hash(stagedExe).Equals(installedHash,StringComparison.OrdinalIgnoreCase);
        }
        if(!EvidenceMatches())return false;
        // Revalidate complete trees after the callback, before deleting any of
        // their contents. A rejected tree is never followed through a link.
        foreach(string root in legacyTrees.Append(stage))InspectTree(root,token);
        foreach(string root in legacyTrees)
            if(!await RetryAsync(()=>DeleteTree(root,null,token),token).ConfigureAwait(false))return false;
        // _internal.old independently blocks future updates. Until BOTH app
        // trees are gone keep the journal, marker and staged EXE for safe retry.
        // Once committed, retire the journal BEFORE destructive stage cleanup:
        // no crash can leave an app journal whose staging proof was deleted.
        if(!EvidenceMatches())return false;
        if(!await RetryAsync(()=>
        {
            using var parents=DirectoryLease.Pin(app);
            if(!EvidenceMatches())throw new InvalidDataException("Legacy evidence changed before retirement.");
            File.Delete(journal);
        },token).ConfigureAwait(false))return false;
        // A locked staged runner may leave inert remnants. There is no recurring
        // retry and no rollback-capable journal left. Keep its marker until last.
        if(await RetryAsync(()=>DeleteTree(stage,markerPath,token,removeRoot:false),token).ConfigureAwait(false))
        {
            stageOwner.Dispose(); // All contents are gone; only a nonrecursive root delete remains.
            await RetryAsync(()=>DeleteEmptyDirectory(stage,token),token).ConfigureAwait(false);
        }
        return true;
    }

    private static async Task<bool> RetryAsync(Action action,CancellationToken token)
    {
        for(int attempt=0;attempt<3;attempt++)
        {
            token.ThrowIfCancellationRequested();
            try{action();return true;}
            catch(InvalidDataException){return false;}
            catch(Exception error)when(error is IOException or UnauthorizedAccessException)
            {
                if(attempt==2)return false;
                await Task.Delay(50*(attempt+1),token).ConfigureAwait(false);
            }
        }
        return false;
    }

    private sealed record TreePlan(List<string> Files,List<string> Directories);
    private static TreePlan InspectTree(string root,CancellationToken token)
    {
        var files=new List<string>();var directories=new List<string>();
        using var parents=DirectoryLease.Pin(Path.GetDirectoryName(root)!);
        UpdatePathSafety.RequireNoReparse(root);
        FileAttributes attributes;
        try{attributes=File.GetAttributes(root);}
        catch(FileNotFoundException){return new(files,directories);}
        catch(DirectoryNotFoundException){return new(files,directories);}
        if((attributes&FileAttributes.Directory)==0)throw new InvalidDataException("Legacy tree is not a directory.");
        var pending=new Stack<string>();pending.Push(root);
        while(pending.TryPop(out string? directory))
        {
            token.ThrowIfCancellationRequested();RequireChild(root,directory);
            using var lease=DirectoryLease.Pin(directory);
            directories.Add(directory);
            foreach(string path in Directory.EnumerateFileSystemEntries(directory))
            {
                token.ThrowIfCancellationRequested();RequireChild(root,path);
                UpdatePathSafety.RequireNoReparse(path);
                FileAttributes entry=File.GetAttributes(path);
                if((entry&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Linked legacy entry.");
                if(Path.GetFileName(path).ToLowerInvariant() is "config.json" or "history.json" or "day-history.json" or "portable" or "portable.txt")
                    throw new InvalidDataException("User data inside a legacy cleanup tree.");
                if((entry&FileAttributes.Directory)!=0)pending.Push(path);else files.Add(path);
                if(files.Count+directories.Count+pending.Count>50000)throw new InvalidDataException("Legacy tree exceeds cleanup bounds.");
            }
        }
        return new(files,directories);
    }

    private static void RequireChild(string root,string path)
    {
        string full=UpdateCommandLine.NormalizePath(path);
        if(!SamePath(full,root)&&!full.StartsWith(Prefix(root),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Legacy entry escapes its verified tree.");
    }

    private static void DeleteTree(string root,string? marker,CancellationToken token,bool removeRoot=true)
    {
        using var parentOwner=DirectoryLease.Pin(Path.GetDirectoryName(root)!);
        UpdatePathSafety.RequireNoReparse(root);
        FileAttributes attributes;
        try{attributes=File.GetAttributes(root);}
        catch(FileNotFoundException){return;}
        catch(DirectoryNotFoundException){return;}
        if((attributes&FileAttributes.Directory)==0)throw new InvalidDataException("Legacy tree was replaced by a file.");
        using var rootOwner=DirectoryLease.Pin(root);
        TreePlan plan=InspectTree(root,token); // Full preflight before the first mutation, on every retry.
        foreach(string file in plan.Files.Where(path=>marker is null||!SamePath(path,marker)))
        {
            token.ThrowIfCancellationRequested();RequireChild(root,file);
            using var parents=DirectoryLease.Pin(Path.GetDirectoryName(file)!);
            UpdatePathSafety.RequireNoReparse(file);File.Delete(file);
        }
        foreach(string directory in plan.Directories.AsEnumerable().Reverse())
        {
            if(SamePath(directory,root))continue;
            token.ThrowIfCancellationRequested();RequireChild(root,directory);
            using var parents=DirectoryLease.Pin(Path.GetDirectoryName(directory)!);
            UpdatePathSafety.RequireNoReparse(directory);Directory.Delete(directory,false);
        }
        using var parent=DirectoryLease.Pin(Path.GetDirectoryName(root)!);
        UpdatePathSafety.RequireNoReparse(root);
        if(marker is not null&&plan.Files.Any(path=>SamePath(path,marker)))
        {
            // Do not remove proof if an unexpected entry appeared during the
            // walk. Nonrecursive deletes also refuse newly populated folders.
            using var lease=DirectoryLease.Pin(root);
            if(Directory.EnumerateFileSystemEntries(root).Any(path=>!SamePath(path,marker)))
                throw new IOException("Staging changed during cleanup.");
            token.ThrowIfCancellationRequested();
            UpdatePathSafety.RequireNoReparse(marker);File.Delete(marker);
        }
        if(removeRoot&&plan.Directories.Count!=0)
        {
            rootOwner.Dispose();
            DeleteEmptyDirectory(root,token);
        }
    }

    private static void DeleteEmptyDirectory(string path,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var parent=DirectoryLease.Pin(Path.GetDirectoryName(path)!);
        UpdatePathSafety.RequireNoReparse(path);Directory.Delete(path,false);
    }

    // Pin every directory ancestor without FILE_SHARE_DELETE while enumerating
    // or deleting a child. A checked ancestor cannot be renamed into a junction
    // between its reparse check and the nonrecursive operation. No raw handle
    // escapes its lexical scope; NativeAOT uses source-generated imports only.
    private sealed partial class DirectoryLease : IDisposable
    {
        private readonly List<SafeFileHandle> handles=[];
        internal static DirectoryLease Pin(string directory)
        {
            var lease=new DirectoryLease();
            try
            {
                var chain=new Stack<string>();
                for(string? path=Path.GetFullPath(directory);path is not null;path=Path.GetDirectoryName(path))chain.Push(path);
                foreach(string path in chain)
                {
                    SafeFileHandle handle=OpenDirectory(path,0x80,3,0,3,0x02200000,0);
                    if(handle.IsInvalid){int error=Marshal.GetLastPInvokeError();handle.Dispose();throw new IOException("Unable to pin cleanup directory.",new Win32Exception(error));}
                    lease.handles.Add(handle);
                    if(!Attributes(handle,9,out var info,8))throw new IOException("Unable to inspect pinned cleanup directory.",new Win32Exception(Marshal.GetLastPInvokeError()));
                    if((info.Flags&0x400)!=0||(info.Flags&0x10)==0)throw new InvalidDataException("Linked or ambiguous cleanup ancestor.");
                }
                return lease;
            }
            catch{lease.Dispose();throw;}
        }
        public void Dispose(){foreach(var handle in handles)handle.Dispose();handles.Clear();}
        [StructLayout(LayoutKind.Sequential)]
        private struct AttributeTag { public uint Flags; public uint Tag; }
        [LibraryImport("kernel32.dll",EntryPoint="CreateFileW",StringMarshalling=StringMarshalling.Utf16,SetLastError=true)]
        private static partial SafeFileHandle OpenDirectory(string path,uint access,uint share,nint security,uint creation,uint flags,nint template);
        [LibraryImport("kernel32.dll",EntryPoint="GetFileInformationByHandleEx",SetLastError=true)]
        [return:MarshalAs(UnmanagedType.Bool)]
        private static partial bool Attributes(SafeFileHandle handle,int kind,out AttributeTag info,uint size);
    }

    private static bool ExactKeys(JsonObject value,IReadOnlyCollection<string> keys)
        => value.Count==keys.Count&&keys.All(value.ContainsKey);
    private static bool SchemaOne(JsonObject value)=>value["schema"] is JsonValue scalar&&scalar.TryGetValue<int>(out int schema)&&schema==1;
    private static string? Text(JsonObject value,string key)=>value[key] is JsonValue scalar&&scalar.TryGetValue<string>(out string? text)?text:null;
    private static bool Digest(string? text)=>text is not null&&UpdatePackageClient.ValidDigest(text);
    private static bool PendingBecameInstalled(JsonObject pending,JsonObject candidate)
    {
        if(Text(pending,"state")!="pending"||Text(candidate,"state")!="installed")return false;
        var expected=(JsonObject)pending.DeepClone();expected["state"]="installed";
        return JsonNode.DeepEquals(expected,candidate);
    }
    private static async Task<byte[]?> WaitForInstalledAsync(string journal,JsonObject pending,CancellationToken token)
    {
        var elapsed=Stopwatch.StartNew();
        while(elapsed.Elapsed<TimeSpan.FromSeconds(5))
        {
            token.ThrowIfCancellationRequested();UpdatePathSafety.RequireNoReparse(journal);
            if(new FileInfo(journal).Length>65536)return null;
            byte[] bytes=File.ReadAllBytes(journal);
            if(JsonNode.Parse(bytes) is not JsonObject current)return null;
            if(PendingBecameInstalled(pending,current))return bytes;
            if(!JsonNode.DeepEquals(pending,current))return null;
            await Task.Delay(100,token).ConfigureAwait(false);
        }
        return null;
    }
    private static bool Strings(JsonNode? node,out string[] values)
    {
        values=[];
        if(node is not JsonArray array||array.Count>256)return false;
        var result=new List<string>();
        foreach(var item in array)
        {
            if(item is not JsonValue value||!value.TryGetValue<string>(out string? text)||text is null)return false;
            result.Add(text);
        }
        values=result.ToArray();return true;
    }
    private static bool Names(JsonNode? node,out string[] names)
    {
        if(!Strings(node,out names)||names.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=names.Length)return false;
        foreach(string name in names)
        {
            UpdatePathSafety.ValidateRelative(name);
            if(name.Contains('/')||UpdatePackageClient.IsProtectedRelativePath(name))return false;
            if(WindowsUpdateInstaller.IsProgramPayloadPath(name))continue;
            if(name is "Assets" or "Rendering" or "Microsoft.UI.Xaml" or "HaloBattery.UI")continue;
            string[] locale=name.Split('-');
            if(locale.Length is < 2 or > 3||name.Length>24||locale.Any(part=>part.Length is < 2 or > 8||!part.All(char.IsAsciiLetter)))return false;
        }
        return true;
    }
    private static bool SamePath(string? first,string second)=>first is not null&&Path.IsPathFullyQualified(first)&&
        UpdateCommandLine.NormalizePath(first).Equals(UpdateCommandLine.NormalizePath(second),StringComparison.OrdinalIgnoreCase);
    private static bool Overlaps(string first,string second)
    {
        first=UpdateCommandLine.NormalizePath(first);second=UpdateCommandLine.NormalizePath(second);
        return first.Equals(second,StringComparison.OrdinalIgnoreCase)||first.StartsWith(Prefix(second),StringComparison.OrdinalIgnoreCase)||second.StartsWith(Prefix(first),StringComparison.OrdinalIgnoreCase);
    }
    private static string Prefix(string value)=>Path.EndsInDirectorySeparator(value)?value:value+Path.DirectorySeparatorChar;
}
