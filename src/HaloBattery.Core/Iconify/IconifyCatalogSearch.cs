using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HaloBattery.Core.Rendering;

namespace HaloBattery.Core.Iconify;

public sealed partial class IconifyCatalogService
{
    private const int SearchMemoLimit=2*1024*1024,ThumbnailMemoLimit=2*1024*1024;
    private sealed record SearchCandidate(int Rank,int Length,string Id,string Fingerprint);
    private sealed record SearchPlan(SearchCandidate[] Candidates,int Bytes);
    private readonly Dictionary<string,SearchPlan> searchPlans=new(StringComparer.Ordinal);
    private readonly List<string> searchPlanOrder=[];
    private int searchPlanBytes;
    private readonly record struct ThumbnailKey(string Icon,int Size,IconRenderOptions State);
    private readonly Dictionary<ThumbnailKey,(JsonObject Row,int Bytes)> thumbnailRows=[];
    private readonly List<ThumbnailKey> thumbnailOrder=[];
    private int thumbnailBytes;
    private sealed record PageSource(string Id,string Name,string Fingerprint);
    private sealed record SourceGroup(string Prefix,PageSource[] Sources);
    private sealed record SourceCommit(string Fingerprint,JsonObject Source);
    private sealed record PagePrefetch(bool Offline,HashSet<string> Refused);

    private static bool ValidName(string value,int prefixLength)
    {
        if(value.Length==0||value.Length+prefixLength+1>258||value[0]=='-'||value[^1]=='-')return false;
        bool hyphen=false;
        foreach(char c in value){if(c=='-'){if(hyphen)return false;hyphen=true;}else{if(c is not (>= 'a' and <= 'z') and not (>= '0' and <= '9'))return false;hyphen=false;}}
        return true;
    }
    private static bool ValidFingerprint(ref Utf8JsonReader reader)
    {
        if(reader.TokenType!=JsonTokenType.String)return false;
        if(reader.ValueIsEscaped)return IconifyJson.Digest(reader.GetString());
        var value=reader.ValueSpan;if(value.Length!=64)return false;
        foreach(byte b in value)if(b is not (>= (byte)'0' and <= (byte)'9') and not (>= (byte)'a' and <= (byte)'f'))return false;
        return true;
    }
    // Search needs names, not400k JsonNode values/fingerprint strings. Every compressed manifest
    // is still SHA-verified, fully shape/count/duplicate/name/digest validated before results escape.
    private void ScanNames(string prefix,string[] tokens,List<SearchCandidate> matches,CancellationToken cancel)
    {
        var entry=Entry(prefix);
        byte[] raw=ReadVerifiedGzip(Path.Combine(catalogRoot,"manifests",prefix+".json.gz"),IconifyJson.Text(entry,"icons_sha256"),8*1024*1024);
        var reader=new Utf8JsonReader(raw,new JsonReaderOptions{MaxDepth=64});
        if(!reader.Read()||reader.TokenType!=JsonTokenType.StartObject)throw new CatalogFailure("license_unverified","Invalid reviewed manifest.");
        var seen=new HashSet<string>(StringComparer.Ordinal);string exact=string.Join('-',tokens);int count=0;
        while(reader.Read()&&reader.TokenType!=JsonTokenType.EndObject)
        {
            if((count++&255)==0)cancel.ThrowIfCancellationRequested();
            if(reader.TokenType!=JsonTokenType.PropertyName)throw new CatalogFailure("license_unverified","Invalid reviewed manifest member.");
            string name=reader.GetString()??"";
            if(!ValidName(name,prefix.Length)||!seen.Add(name)||!reader.Read()||!ValidFingerprint(ref reader))throw new CatalogFailure("license_unverified","Invalid reviewed name/fingerprint.");
            if(!tokens.All(t=>name.Contains(t,StringComparison.Ordinal)))continue;
            var words=name.Split('-');int rank=name==exact?0:tokens.All(t=>words.Contains(t,StringComparer.Ordinal))?1:tokens.All(t=>words.Any(w=>w.StartsWith(t,StringComparison.Ordinal)))?2:3;
            matches.Add(new(rank,name.Length,prefix+":"+name,reader.GetString()!));
            if(matches.Count>500000)throw new CatalogFailure("invalid_request","Search exceeds catalogue page limit.");
        }
        if(reader.TokenType!=JsonTokenType.EndObject||reader.Read()||count!=IconifyJson.Number(entry["icons_count"],-1))throw new CatalogFailure("license_unverified","Manifest count/shape mismatch.");
    }
    private SearchCandidate[] NameMatches(string key,string? prefix,string[] tokens,CancellationToken cancel,out bool cached,out int scanned)
    {
        scanned=0;
        if(searchPlans.TryGetValue(key,out var hit))
        {cached=true;searchPlanOrder.Remove(key);searchPlanOrder.Add(key);return hit.Candidates;}
        cached=false;var matches=new List<SearchCandidate>();
        foreach(var collection in ((JsonObject)registry!["collections"]!).OrderBy(p=>p.Key,StringComparer.Ordinal))
        {cancel.ThrowIfCancellationRequested();if(prefix is not null&&prefix!=collection.Key)continue;ScanNames(collection.Key,tokens,matches,cancel);scanned++;}
        matches.Sort((a,b)=>{int value=a.Rank.CompareTo(b.Rank);if(value==0)value=a.Length.CompareTo(b.Length);return value!=0?value:StringComparer.Ordinal.Compare(a.Id,b.Id);});
        var ordered=matches.ToArray();long bytes=ordered.Sum(value=>104L+(value.Id.Length+value.Fingerprint.Length)*2L);
        // Retain small query answers only. A broad search never becomes a permanent whole-catalogue index.
        if(bytes<=SearchMemoLimit)
        {
            while(searchPlanOrder.Count>=4||searchPlanBytes+bytes>SearchMemoLimit)
            {string oldest=searchPlanOrder[0];searchPlanOrder.RemoveAt(0);searchPlanBytes-=searchPlans[oldest].Bytes;searchPlans.Remove(oldest);}
            searchPlans.Add(key,new(ordered,(int)bytes));searchPlanOrder.Add(key);searchPlanBytes+=(int)bytes;
        }
        return ordered;
    }
    private void MemoThumbnail(ThumbnailKey key,JsonObject row)
    {
        int bytes=checked(Encoding.UTF8.GetByteCount(row.ToJsonString())*2+512);if(bytes>ThumbnailMemoLimit)return;
        if(thumbnailRows.Remove(key,out var old)){thumbnailBytes-=old.Bytes;thumbnailOrder.Remove(key);}
        while(thumbnailOrder.Count>=150||thumbnailBytes+bytes>ThumbnailMemoLimit)
        {var first=thumbnailOrder[0];thumbnailOrder.RemoveAt(0);thumbnailBytes-=thumbnailRows[first].Bytes;thumbnailRows.Remove(first);}
        thumbnailRows[key]=((JsonObject)row.DeepClone(),bytes);thumbnailOrder.Add(key);thumbnailBytes+=bytes;
    }
    private bool CollectionMatches(string prefix,JsonObject actual)
    {
        var entry=Entry(prefix);var license=entry["api_license"]??entry["license"];
        return IconifyJson.Text(actual,"name")==IconifyJson.Text(entry,"name")&&Same(actual["author"],entry["author"])&&
            !new[]{"spdx","title","url"}.Any(key=>IconifyJson.Text(actual["license"],key)!=IconifyJson.Text(license,key));
    }
    private static bool Transient(CatalogFailure failure)=>failure.Code is "offline" or "api_error" or "rate_limit";
    private sealed record SourceBatch(SourceGroup Group,SourceCommit[] Verified,string[] Refused);
    private async Task<PagePrefetch> PrefetchPageSources(SearchCandidate[] candidates,CancellationToken cancel,Action<string[]> ready)
    {
        var groups=new List<SourceGroup>();var cached=new List<string>();var refused=new HashSet<string>(StringComparer.Ordinal);
        foreach(var family in candidates.GroupBy(item=>IconifyJson.Parts(item.Id).Prefix,StringComparer.Ordinal))
        {
            var pending=new List<PageSource>();
            foreach(var item in family)
            {
                cancel.ThrowIfCancellationRequested();
                // Fingerprint came from this request's fully verified manifest scan/memo, never API names.
                if(!IconifyJson.Digest(item.Fingerprint))throw new CatalogFailure("license_unverified","Invalid reviewed search fingerprint.");
                if(sources.ContainsKey(item.Fingerprint)||CachedSource(item.Fingerprint) is not null){cached.Add(item.Id);continue;}
                pending.Add(new(item.Id,IconifyJson.Parts(item.Id).Name,item.Fingerprint));
            }
            if(pending.Count>0)groups.Add(new(family.Key,pending.ToArray()));
        }
        if(cached.Count>0)ready(cached.ToArray());
        if(groups.Count==0)return new(false,refused);
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(cancel);var token=stop.Token;
        int cursor=-1,networkFailed=0;
        async Task<HashSet<string>> Licenses()
        {
            var approved=groups.Where(group=>checkedCollections.Contains(group.Prefix)).Select(group=>group.Prefix).ToHashSet(StringComparer.Ordinal);
            var missing=groups.Where(group=>!approved.Contains(group.Prefix)).ToArray();if(missing.Length==0)return approved;
            try
            {
                var info=await Fetch("/collections",missing.Length==1?"prefix="+Uri.EscapeDataString(missing[0].Prefix):"",token).ConfigureAwait(false);
                foreach(var group in missing)
                {
                    var actual=info[group.Prefix] as JsonObject;
                    if(actual is null&&missing.Length==1&&info.ContainsKey("name"))actual=info;
                    if(actual is not null&&CollectionMatches(group.Prefix,actual))approved.Add(group.Prefix);
                }
            }
            catch(CatalogFailure failure)when(Transient(failure)){Interlocked.Exchange(ref networkFailed,1);}
            return approved;
        }
        // Metadata is admitted first, then provisional source HTTP concurrently under the SAME4-request gate.
        // Provisional results cannot render or enter disk/RAM caches until metadata and every body SHA approve.
        var licenses=Licenses();
        var queue=System.Threading.Channels.Channel.CreateBounded<SourceBatch>(new System.Threading.Channels.BoundedChannelOptions(4){SingleReader=true,FullMode=System.Threading.Channels.BoundedChannelFullMode.Wait});
        async Task Worker()
        {
            while(Volatile.Read(ref networkFailed)==0)
            {
                int index=Interlocked.Increment(ref cursor);if(index>=groups.Count)return;
                var group=groups[index];var verified=new List<SourceCommit>();var rejected=new List<string>();
                try
                {
                    var data=await Fetch("/"+group.Prefix+".json","icons="+Uri.EscapeDataString(string.Join(',',group.Sources.Select(value=>value.Name))),token).ConfigureAwait(false);
                    if(IconifyJson.Text(data,"prefix")!=group.Prefix)throw new CatalogFailure("api_error","Unexpected source collection.");
                    foreach(var item in group.Sources)
                    {
                        token.ThrowIfCancellationRequested();
                        try{var source=CanonicalSource(data,item.Name);if(IconifyJson.Hash(source)==item.Fingerprint)verified.Add(new(item.Fingerprint,source));else rejected.Add(item.Id);}
                        catch(CatalogFailure){rejected.Add(item.Id);}
                    }
                }
                catch(CatalogFailure failure)when(Transient(failure)){Interlocked.Exchange(ref networkFailed,1);}
                await queue.Writer.WriteAsync(new(group,verified.ToArray(),rejected.ToArray()),token).ConfigureAwait(false);
            }
        }
        async Task Produce()
        {
            try{await Task.WhenAll(Enumerable.Range(0,Math.Min(4,groups.Count)).Select(_=>Worker())).ConfigureAwait(false);queue.Writer.TryComplete();}
            catch(Exception error){queue.Writer.TryComplete(error);throw;}
        }
        var producing=Produce();bool wrote=false;
        try
        {
            var approved=await licenses.ConfigureAwait(false);
            foreach(string prefix in approved)checkedCollections.Add(prefix);
            foreach(var group in groups)if(!approved.Contains(group.Prefix))foreach(var item in group.Sources)refused.Add(item.Id);
            await foreach(var batch in queue.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                if(!approved.Contains(batch.Group.Prefix))continue;
                refused.UnionWith(batch.Refused);
                foreach(var value in batch.Verified){token.ThrowIfCancellationRequested();CacheSource(value.Fingerprint,value.Source,prune:false);wrote=true;}
                ready(batch.Group.Sources.Where(item=>!refused.Contains(item.Id)).Select(item=>item.Id).ToArray());
            }
            await producing.ConfigureAwait(false);
        }
        finally
        {
            if(!producing.IsCompleted)stop.Cancel();
            try{await producing.ConfigureAwait(false);}catch(OperationCanceledException)when(stop.IsCancellationRequested&&!cancel.IsCancellationRequested){}
            if(wrote)try{string directory=Path.Combine(profile,"iconify","sources");Safe(directory);if(Directory.Exists(directory))PruneSourceFiles(directory);}catch(Exception error)when(error is IOException or UnauthorizedAccessException){}
        }
        return new(Volatile.Read(ref networkFailed)!=0,refused);
    }
    private async Task<JsonObject> Search(CatalogRequest r,IconRenderOptions state,JsonObject reply,CancellationToken cancel,long requestedAt,Action<JsonObject>? progress)
    {
        long namesAt=Stopwatch.GetTimestamp(),callsBefore=Interlocked.Read(ref httpRequests),mastersBefore=Interlocked.Read(ref fullMasterBuilds);
        string query=string.Join(' ',r.Query.Trim().ToLowerInvariant().Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
        if(query.Length==0)query=string.IsNullOrEmpty(state.Kind)||state.Kind=="none"?"battery":state.Kind.Replace('_',' ');
        string? prefix=null;int colon=query.IndexOf(':');if(colon>=0){prefix=query[..colon];query=query[(colon+1)..];}
        var tokens=Regex.Matches(query,"[a-z0-9]+",RegexOptions.CultureInvariant).Select(m=>m.Value).ToArray();
        if(tokens.Length==0)throw new CatalogFailure("invalid_request","Enter an icon name.");
        string nameKey=(prefix??"")+"\n"+string.Join(' ',tokens);
        var ordered=NameMatches(nameKey,prefix,tokens,cancel,out bool memo,out int manifests);
        double nameMs=Stopwatch.GetElapsedTime(namesAt).TotalMilliseconds;
        var page=ordered.Skip(r.Start).Take(PageSize).ToArray();var byId=page.ToDictionary(item=>item.Id,StringComparer.Ordinal);
        var rows=new Dictionary<string,JsonObject>(StringComparer.Ordinal);var failed=new HashSet<string>(StringComparer.Ordinal);
        bool offline=false;int hits=0,workSize=0,partialCount=0,lastSent=0;double renderMs=0,sourceMs=0;double? first=null;long sourceAt=Stopwatch.GetTimestamp(),lastSentAt=0;
        var contextParts=new JsonArray(r.DeviceKey,query,prefix,r.Size,state.Level,state.Charging,state.Online,state.LowThreshold,state.LightTaskbar,state.ClassicRing,IconifyJson.Text(registry,"iconify_revision"));
        // Previews draw the ring colour (#590); the default keeps the earlier key.
        // Cast to JsonNode so Add binds to its JsonNode overload: the generic Add<T> (also for T = JsonValue) is not trim/AOT safe.
        if(state.Ring!=RingColor.Default)contextParts.Add((JsonNode?)JsonValue.Create(state.Ring.Mode+":"+RingColorSettings.Hex(state.Ring.Rgb)));
        string context=IconifyJson.Hash(contextParts);
        JsonObject Packet(bool partial)
        {
            var packet=Envelope(r);var items=new JsonArray();int bytes=0;
            foreach(var candidate in page)if(rows.TryGetValue(candidate.Id,out var row)){bytes+=Encoding.UTF8.GetByteCount(row.ToJsonString());if(bytes>3*1024*1024)throw new CatalogFailure("api_error","Page exceeds preview budget.");items.Add((JsonNode)row.DeepClone());}
            packet["items"]=items;packet["nextStart"]=r.Start+PageSize<ordered.Length?r.Start+PageSize:0;packet["hasMore"]=r.Start+PageSize<ordered.Length;
            packet["cached"]=memo||hits>0||offline;packet["offline"]=offline;packet["skipped"]=partial?failed.Count:page.Length-rows.Count;packet["pageSize"]=PageSize;packet["contextKey"]=context;
            packet["total"]=ordered.Length;packet["totalExact"]=true;packet["pageCount"]=(ordered.Length+PageSize-1)/PageSize;if(partial)packet["partial"]=true;
            packet["metrics"]=new JsonObject{["requestMs"]=Stopwatch.GetElapsedTime(requestedAt).TotalMilliseconds,["nameMs"]=nameMs,["sourceMs"]=partial?Stopwatch.GetElapsedTime(sourceAt).TotalMilliseconds:sourceMs,["renderMs"]=renderMs,["firstVerifiedMs"]=first,["httpRequests"]=Interlocked.Read(ref httpRequests)-callsBefore,["manifestReads"]=manifests,["nameCacheHit"]=memo,["thumbnailHits"]=hits,["cachedQueryBytes"]=searchPlanBytes,["cachedThumbnailBytes"]=thumbnailBytes,["cachedManifestNames"]=indexes.Values.Sum(index=>index.Count),["maximumHttpConcurrency"]=Volatile.Read(ref maximumHttpRequests),["galleryRasterMax"]=workSize,["selectedMastersBuiltForSearch"]=Interlocked.Read(ref fullMasterBuilds)-mastersBefore,["partialReplies"]=partialCount};
            return packet;
        }
        void PublishProgress()
        {
            if(progress is null||rows.Count==0||rows.Count==lastSent)return;
            if(lastSent>0&&rows.Count-lastSent<8&&Stopwatch.GetElapsedTime(lastSentAt).TotalMilliseconds<200)return;
            cancel.ThrowIfCancellationRequested();partialCount++;var packet=Packet(true);lastSent=rows.Count;lastSentAt=Stopwatch.GetTimestamp();
            try{progress(packet);}catch(Exception error){System.Diagnostics.Debug.WriteLine(error);}
        }
        void RenderReady(string[] ids)
        {
            foreach(string id in ids)
            {
                cancel.ThrowIfCancellationRequested();if(rows.ContainsKey(id)||failed.Contains(id)||!byId.TryGetValue(id,out var candidate))continue;
                long renderAt=Stopwatch.GetTimestamp();
                try
                {
                    var key=new ThumbnailKey(id,r.Size,state);JsonObject row;
                    if(thumbnailRows.TryGetValue(key,out var saved)){row=(JsonObject)saved.Row.DeepClone();thumbnailOrder.Remove(key);thumbnailOrder.Add(key);hits++;}
                    else{row=GalleryAttribution(id);row["preview"]=Convert.ToBase64String(GalleryPreview(candidate,state,r.Size,out int used));workSize=Math.Max(workSize,used);MemoThumbnail(key,row);}
                    rows[id]=row;first??=Stopwatch.GetElapsedTime(requestedAt).TotalMilliseconds;
                }
                catch(CatalogFailure failure)when(failure.Code is "unsupported_svg" or "license_unverified" or "offline" or "api_error" or "rate_limit"){failed.Add(id);if(Transient(failure))offline=true;}
                finally{renderMs+=Stopwatch.GetElapsedTime(renderAt).TotalMilliseconds;}
            }
            PublishProgress();
        }
        // Warm verified PNGs can appear even before any missing source/metadata requests finish.
        RenderReady(page.Where(value=>thumbnailRows.ContainsKey(new(value.Id,r.Size,state))).Select(value=>value.Id).ToArray());
        var missing=page.Where(value=>!rows.ContainsKey(value.Id)).ToArray();
        var prefetched=await PrefetchPageSources(missing,cancel,RenderReady).ConfigureAwait(false);offline|=prefetched.Offline;failed.UnionWith(prefetched.Refused);
        sourceMs=Stopwatch.GetElapsedTime(sourceAt).TotalMilliseconds;
        return Packet(false);
    }
}
