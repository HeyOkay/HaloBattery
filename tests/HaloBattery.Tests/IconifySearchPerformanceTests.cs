using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using HaloBattery.Core.Iconify;
using HaloBattery.Core.Rendering;

namespace HaloBattery.Tests;

public sealed class IconifySearchPerformanceTests
{
    private static readonly IconRenderOptions State=new(65,Size:80);
    [Fact]
    public async Task CurrentPageUsesOneMetadataBatchAndAtMostFourCollectionRequestsThenWarmPageNeedsNoHttpOrScan()
    {
        using var f=new Fixture();f.BlockSources=true;using var http=f.Client();using var service=new IconifyCatalogService(f.Profile,f.Catalog,http,f.RegistrySha);
        var pending=service.RequestAsync(new(1,"search","dev","mouse"),State,20);
        await f.FourActive.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(4,Volatile.Read(ref f.Active));Assert.Equal(4,Volatile.Read(ref f.Maximum));Assert.False(pending.IsCompleted);
        f.Release.TrySetResult();var page=await pending.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Null(page["errorCode"]);Assert.Equal(72,page["total"]!.GetValue<int>());Assert.Equal(50,Assert.IsType<JsonArray>(page["items"]).Count);
        Assert.Equal(1,Volatile.Read(ref f.MetadataRequests));Assert.Equal(5,Volatile.Read(ref f.SourceRequests));Assert.Equal(50,Volatile.Read(ref f.RequestedIcons));
        Assert.Equal(4,Volatile.Read(ref f.Maximum));Assert.False(Directory.Exists(Path.Combine(f.Profile,"iconify","assets")));
        var metrics=page["metrics"]!;Assert.Equal(6,metrics["manifestReads"]!.GetValue<int>());Assert.False(metrics["nameCacheHit"]!.GetValue<bool>());Assert.Equal(6,metrics["httpRequests"]!.GetValue<long>());
        Assert.InRange(metrics["firstVerifiedMs"]!.GetValue<double>(),0,metrics["requestMs"]!.GetValue<double>());
        int calls=Volatile.Read(ref f.Requests);
        var warm=await service.RequestAsync(new(2,"search","dev","mouse"),State,20);
        Assert.Equal(calls,Volatile.Read(ref f.Requests));Assert.True(warm["metrics"]!["nameCacheHit"]!.GetValue<bool>());Assert.Equal(0,warm["metrics"]!["manifestReads"]!.GetValue<int>());Assert.Equal(50,warm["metrics"]!["thumbnailHits"]!.GetValue<int>());
        Assert.Equal(page["items"]!.ToJsonString(),warm["items"]!.ToJsonString());
        Assert.InRange(warm["metrics"]!["cachedQueryBytes"]!.GetValue<int>(),1,2*1024*1024);Assert.InRange(warm["metrics"]!["cachedThumbnailBytes"]!.GetValue<int>(),1,2*1024*1024);
        // Next-page names reuse the small answer, fetching only its new page sources.
        var next=await service.RequestAsync(new(3,"search","dev","mouse",Start:50),State,20);
        Assert.Equal(22,Assert.IsType<JsonArray>(next["items"]).Count);Assert.Equal(0,next["metrics"]!["manifestReads"]!.GetValue<int>());Assert.Equal(72,Volatile.Read(ref f.RequestedIcons));
    }
    [Fact]
    public async Task ChangedBatchSourceOrLicenseNeverEntersSelectionOrThumbnailCache()
    {
        const string changedSource="set-a:mouse-000";using var f=new Fixture();f.ChangeSource=changedSource;f.ChangeLicense="set-b";
        using var http=f.Client();using var service=new IconifyCatalogService(f.Profile,f.Catalog,http,f.RegistrySha);
        var page=await service.RequestAsync(new(1,"search","dev","mouse"),State,20);
        Assert.Null(page["errorCode"]);Assert.Equal(13,page["skipped"]!.GetValue<int>());Assert.False(page["offline"]!.GetValue<bool>());
        var rows=Assert.IsType<JsonArray>(page["items"]);Assert.DoesNotContain(rows,row=>{string id=row!["id"]!.GetValue<string>();return id==changedSource||id.StartsWith("set-b:",StringComparison.Ordinal);});
        string rejected=Path.Combine(f.Profile,"iconify","sources",f.Fingerprints[changedSource]+".json");Assert.False(File.Exists(rejected));
        var refused=await service.RequestAsync(new(2,"apply","dev",IconId:changedSource),State,20);
        Assert.Equal("license_unverified",refused["errorCode"]!.GetValue<string>());Assert.Null(refused["applied"]);Assert.False(Directory.Exists(Path.Combine(f.Profile,"iconify","assets")));
    }
    [Fact]
    public async Task CancellingAParallelPageDrainsEveryWorkerWithoutSavingUnverifiedOrCancelledSources()
    {
        using var f=new Fixture();f.BlockSources=true;using var http=f.Client();using var service=new IconifyCatalogService(f.Profile,f.Catalog,http,f.RegistrySha);using var cancel=new CancellationTokenSource();
        var search=service.RequestAsync(new(1,"search","dev","mouse"),State,20,cancel.Token);
        await f.FourActive.Task.WaitAsync(TimeSpan.FromSeconds(5));cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>search);
        Assert.Equal(4,Volatile.Read(ref f.Cancelled));Assert.Equal(0,Volatile.Read(ref f.Active));Assert.False(f.Release.Task.IsCompleted);
        Assert.False(Directory.Exists(Path.Combine(f.Profile,"iconify","sources")));Assert.False(Directory.Exists(Path.Combine(f.Profile,"iconify","assets")));
        f.BlockSources=false;
        var detail=await service.RequestAsync(new(2,"details","dev",IconId:"set-a:mouse-000"),State,20);
        Assert.Null(detail["errorCode"]);Assert.Equal(80,SKWidth(detail["detail"]!["preview80"]!.GetValue<string>()));
    }
    [Fact]
    public async Task HideReleasesQueryAndThumbnailMemoButVerifiedDiskSourcesRemainUsableOffline()
    {
        using var f=new Fixture();using var http=f.Client();using var service=new IconifyCatalogService(f.Profile,f.Catalog,http,f.RegistrySha);
        var first=await service.RequestAsync(new(1,"search","dev","mouse"),State,20);Assert.Null(first["errorCode"]);int calls=Volatile.Read(ref f.Requests);
        await service.SuspendAsync();f.Offline=true;
        var reopened=await service.RequestAsync(new(2,"search","dev","mouse"),State,20);
        Assert.Null(reopened["errorCode"]);Assert.Equal(calls,Volatile.Read(ref f.Requests));Assert.False(reopened["metrics"]!["nameCacheHit"]!.GetValue<bool>());Assert.Equal(6,reopened["metrics"]!["manifestReads"]!.GetValue<int>());Assert.Equal(0,reopened["metrics"]!["thumbnailHits"]!.GetValue<int>());
        Assert.Equal(first["items"]!.ToJsonString(),reopened["items"]!.ToJsonString());
    }
    [Fact]
    public async Task QueryMemoKeepsAtMostFourAnswersAndStreamingManifestStillRejectsDuplicateNames()
    {
        using var f=new Fixture();using var http=f.Client();using var service=new IconifyCatalogService(f.Profile,f.Catalog,http,f.RegistrySha);
        for(int i=0;i<5;i++){var empty=await service.RequestAsync(new(i,"search","dev","unknown-"+(char)('a'+i)+":mouse"),State,20);Assert.Equal(0,empty["total"]!.GetValue<int>());}
        var evicted=await service.RequestAsync(new(6,"search","dev","unknown-a:mouse"),State,20);Assert.False(evicted["metrics"]!["nameCacheHit"]!.GetValue<bool>());Assert.Equal(0,Volatile.Read(ref f.Requests));
        using var duplicate=new Fixture(duplicate:true);using var http2=duplicate.Client();using var invalid=new IconifyCatalogService(duplicate.Profile,duplicate.Catalog,http2,duplicate.RegistrySha);
        var refused=await invalid.RequestAsync(new(7,"search","dev","mouse"),State,20);Assert.Equal("license_unverified",refused["errorCode"]!.GetValue<string>());Assert.Equal(0,Volatile.Read(ref duplicate.Requests));
    }
    [Fact]
    public async Task ColdApplyStillUsesFullReviewedApiEvidenceAndExistingAssetValidator()
    {
        using var f=new Fixture();using var http=f.Client();using var service=new IconifyCatalogService(f.Profile,f.Catalog,http,f.RegistrySha);
        var applied=await service.RequestAsync(new(1,"apply","dev",IconId:"set-a:mouse-000"),State,20);
        Assert.Null(applied["errorCode"]);Assert.True(applied["applied"]!.GetValue<bool>());Assert.Equal(2,Volatile.Read(ref f.Requests));
        string id=applied["assetId"]!.GetValue<string>();Assert.NotNull(VerifiedPreviewGlyph.Load(f.Profile,id,f.Catalog));
        service.SetSelectedAssets([id]);var licenses=await service.RequestAsync(new(2,"licenses"),State,20);string legal=licenses["attributions"]!.ToJsonString();Assert.Contains("Copyright performance fixture",legal);Assert.Contains("Fixture authors",legal);Assert.Contains("MIT",legal);
    }
    [Fact]
    public async Task VerifiedPartialAppearsBeforeBlockedRemainderAndPacketsRemainIndependent()
    {
        using var f=new Fixture();f.BlockSources=true;f.EarlySourcePrefix="set-a";using var http=f.Client();using var service=new IconifyCatalogService(f.Profile,f.Catalog,http,f.RegistrySha);
        var first=new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        var search=service.RequestAsync(new(20,"search","dev","mouse"),State,20,progress:packet=>first.TrySetResult(packet));
        var partial=await first.Task.WaitAsync(TimeSpan.FromSeconds(5));Assert.False(search.IsCompleted);Assert.True(partial["partial"]!.GetValue<bool>());Assert.Equal(20,partial["id"]!.GetValue<long>());Assert.Equal("search",partial["action"]!.GetValue<string>());
        var items=Assert.IsType<JsonArray>(partial["items"]);Assert.InRange(items.Count,1,49);Assert.All(items,row=>Assert.Equal(40,SKWidth(row!["preview"]!.GetValue<string>())));
        string immutable=partial.ToJsonString();Assert.False(Directory.Exists(Path.Combine(f.Profile,"iconify","assets")));
        f.Release.TrySetResult();var final=await search.WaitAsync(TimeSpan.FromSeconds(15));Assert.Null(final["partial"]);Assert.Equal(50,Assert.IsType<JsonArray>(final["items"]).Count);Assert.Equal(immutable,partial.ToJsonString());
        Assert.Equal(0,final["metrics"]!["selectedMastersBuiltForSearch"]!.GetValue<long>());Assert.InRange(final["metrics"]!["galleryRasterMax"]!.GetValue<int>(),32,768);
    }
    [Fact]
    public async Task DetailsSupersedesProgressiveBrowseAndNoOldPacketsFollowRetirement()
    {
        using var f=new Fixture();f.BlockSources=true;f.EarlySourcePrefix="set-a";using var http=f.Client();using var service=new IconifyCatalogService(f.Profile,f.Catalog,http,f.RegistrySha);
        var first=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);int packets=0;
        var search=service.RequestAsync(new(21,"search","dev","mouse"),State,20,progress:_=>{Interlocked.Increment(ref packets);first.TrySetResult();});
        await first.Task.WaitAsync(TimeSpan.FromSeconds(5));f.BlockSources=false;
        var detail=service.RequestAsync(new(22,"details","dev",IconId:"set-a:mouse-000"),State,20);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>search);int retiredPackets=Volatile.Read(ref packets);
        var selected=await detail.WaitAsync(TimeSpan.FromSeconds(10));Assert.Null(selected["errorCode"]);Assert.Equal(80,SKWidth(selected["detail"]!["preview80"]!.GetValue<string>()));Assert.Equal(retiredPackets,Volatile.Read(ref packets));Assert.Equal(0,Volatile.Read(ref f.Active));Assert.False(Directory.Exists(Path.Combine(f.Profile,"iconify","assets")));
    }
    [Fact]
    public async Task ProvisionalSourceHttpOverlapsMetadataButCannotRenderOrPersistBeforeApproval()
    {
        using var f=new Fixture();f.BlockMetadata=true;f.AllLicensesChanged=true;using var http=f.Client();using var service=new IconifyCatalogService(f.Profile,f.Catalog,http,f.RegistrySha);int packets=0;
        var search=service.RequestAsync(new(23,"search","dev","mouse"),State,20,progress:_=>Interlocked.Increment(ref packets));
        await f.MetadataEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));await f.ThreeSources.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(search.IsCompleted);Assert.Equal(0,Volatile.Read(ref packets));Assert.False(Directory.Exists(Path.Combine(f.Profile,"iconify","sources")));Assert.False(Directory.Exists(Path.Combine(f.Profile,"iconify","assets")));
        f.MetadataRelease.TrySetResult();var refused=await search.WaitAsync(TimeSpan.FromSeconds(10));Assert.Null(refused["errorCode"]);Assert.Empty(Assert.IsType<JsonArray>(refused["items"]));Assert.Equal(0,Volatile.Read(ref packets));Assert.False(Directory.Exists(Path.Combine(f.Profile,"iconify","sources")));Assert.InRange(refused["metrics"]!["maximumHttpConcurrency"]!.GetValue<int>(),1,4);
    }
    [Theory]
    [InlineData("<image href=\"https://example.invalid/art.png\"/>")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<rect width=\"16\" height=\"16\" fill=\"url(https://example.invalid/paint)\"/>")]
    [InlineData("<svg><circle r=\"3\"/></svg>")]
    public async Task SmallThumbnailsAndFullSelectionShareTheSameRemoteResourceAndMarkupRefusals(string body)
    {
        using var f=new Fixture(bodyOverride:body);using var http=f.Client();using var service=new IconifyCatalogService(f.Profile,f.Catalog,http,f.RegistrySha);
        var page=await service.RequestAsync(new(24,"search","dev","set-a:mouse-000"),State,20);Assert.Null(page["errorCode"]);Assert.Empty(Assert.IsType<JsonArray>(page["items"]));Assert.Equal(1,page["skipped"]!.GetValue<int>());Assert.Equal(0,page["metrics"]!["selectedMastersBuiltForSearch"]!.GetValue<long>());
        var selected=await service.RequestAsync(new(25,"apply","dev",IconId:"set-a:mouse-000"),State,20);Assert.Equal("unsupported_svg",selected["errorCode"]!.GetValue<string>());Assert.False(Directory.Exists(Path.Combine(f.Profile,"iconify","assets")));
    }
    [Theory]
    [InlineData("<circle cx=\"8\" cy=\"8\" r=\"6\" fill=\"currentColor\"/>",false,false)]
    [InlineData("<circle cx=\"8\" cy=\"8\" r=\"6\" fill=\"currentColor\"/>",true,true)]
    [InlineData("<rect x=\"2\" y=\"3\" width=\"12\" height=\"10\" fill=\"#e04080\"/>",false,false)]
    [InlineData("<rect x=\"2\" y=\"3\" width=\"12\" height=\"10\" fill=\"#e04080\"/>",true,true)]
    [InlineData("<rect x=\"2\" y=\"2\" width=\"6\" height=\"12\" fill=\"#ff0000\"/><rect x=\"8\" y=\"2\" width=\"6\" height=\"12\" fill=\"currentColor\"/>",false,false)]
    [InlineData("<rect x=\"2\" y=\"2\" width=\"6\" height=\"12\" fill=\"#ff0000\"/><rect x=\"8\" y=\"2\" width=\"6\" height=\"12\" fill=\"currentColor\"/>",true,true)]
    public async Task SmallThumbnailKeepsFrozenRingColorsPlacementAndFullMasterSelection(string body,bool light,bool classic)
    {
        using var f=new Fixture(bodyOverride:body);using var http=f.Client();using var service=new IconifyCatalogService(f.Profile,f.Catalog,http,f.RegistrySha);var state=State with{LightTaskbar=light,ClassicRing=classic};
        var page=await service.RequestAsync(new(26,"search","dev","set-a:mouse-000"),state,20);Assert.Null(page["errorCode"]);var row=Assert.Single(Assert.IsType<JsonArray>(page["items"]));byte[] preview=Convert.FromBase64String(row!["preview"]!.GetValue<string>());Assert.Equal(0,page["metrics"]!["selectedMastersBuiltForSearch"]!.GetValue<long>());
        var applied=await service.RequestAsync(new(27,"apply","dev",IconId:"set-a:mouse-000"),state,20);Assert.Null(applied["errorCode"]);var glyph=Assert.IsType<VerifiedPreviewGlyphData>(VerifiedPreviewGlyph.Load(f.Profile,applied["assetId"]!.GetValue<string>(),f.Catalog));using(var master=SkiaSharp.SKBitmap.Decode(glyph.MasterPng))Assert.Equal(1024,master.Height);
        using var frozen=new SettingsPreviewRenderer();byte[] before80=Convert.FromBase64String(frozen.Render(state with{Size=80,RingOnly=false,Percentage=false,Brand="default",BrandColor=false},false,glyph.MasterPng,glyph.Mode,glyph.BuiltinKind,glyph.RendererRevision).Png);
        using var beforeImage=SkiaSharp.SKBitmap.Decode(before80);using var before=new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(40,40,SkiaSharp.SKColorType.Rgba8888,SkiaSharp.SKAlphaType.Premul));using(var canvas=new SkiaSharp.SKCanvas(before)){canvas.Clear(SkiaSharp.SKColors.Transparent);canvas.DrawBitmap(beforeImage,new SkiaSharp.SKRect(0,0,40,40),new SkiaSharp.SKSamplingOptions(SkiaSharp.SKCubicResampler.Mitchell));}
        using var after=SkiaSharp.SKBitmap.Decode(preview);Assert.Equal(40,after.Width);Assert.Equal(40,after.Height);
        for(int y=0;y<40;y++)for(int x=0;x<40;x++)if(Math.Pow(x+.5-20,2)+Math.Pow(y+.5-20,2)>16*16)
        {
            var a=before.GetPixel(x,y);var b=after.GetPixel(x,y);Assert.InRange(Math.Abs(a.Alpha-b.Alpha),0,1);if(a.Alpha>10){Assert.InRange(Math.Abs(a.Red-b.Red),0,1);Assert.InRange(Math.Abs(a.Green-b.Green),0,1);Assert.InRange(Math.Abs(a.Blue-b.Blue),0,1);}
        }
        var oldBounds=GlyphBounds(before);var newBounds=GlyphBounds(after);Assert.InRange(Math.Abs(oldBounds.Left-newBounds.Left),0,1);Assert.InRange(Math.Abs(oldBounds.Right-newBounds.Right),0,1);Assert.InRange(Math.Abs(oldBounds.Top-newBounds.Top),0,1);Assert.InRange(Math.Abs(oldBounds.Bottom-newBounds.Bottom),0,1);
    }
    private static SkiaSharp.SKRectI GlyphBounds(SkiaSharp.SKBitmap image)
    {
        int left=40,top=40,right=0,bottom=0;
        for(int y=0;y<40;y++)for(int x=0;x<40;x++)if(Math.Pow(x+.5-20,2)+Math.Pow(y+.5-20,2)<15*15&&image.GetPixel(x,y).Alpha>=16){left=Math.Min(left,x);top=Math.Min(top,y);right=Math.Max(right,x+1);bottom=Math.Max(bottom,y+1);}
        Assert.True(right>left&&bottom>top);return new(left,top,right,bottom);
    }
    private static int SKWidth(string png){using var image=SkiaSharp.SKBitmap.Decode(Convert.FromBase64String(png));return image.Width;}
    private sealed class Handler(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> send):HttpMessageHandler
    {protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)=>send(request,token);}
    private sealed class Fixture:IDisposable
    {
        private readonly string root=Path.Combine(Path.GetTempPath(),"HaloBatteryIconifyPerf-"+Guid.NewGuid().ToString("N"));
        private readonly JsonObject entries=new();private readonly Dictionary<string,string> bodies=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,string> Fingerprints=new(StringComparer.Ordinal);
        internal string Profile=>Path.Combine(root,"profile");internal string Catalog=>Path.Combine(root,"catalog");
        internal string RegistrySha=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(Catalog,"registry.json.gz"))));
        internal volatile bool BlockSources,BlockMetadata,AllLicensesChanged,Offline;internal string? EarlySourcePrefix,ChangeSource,ChangeLicense;
        internal int Requests,MetadataRequests,SourceRequests,RequestedIcons,Active,Maximum,Cancelled;
        internal readonly TaskCompletionSource MetadataEntered=new(TaskCreationOptions.RunContinuationsAsynchronously),MetadataRelease=new(TaskCreationOptions.RunContinuationsAsynchronously),ThreeSources=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource FourActive=new(TaskCreationOptions.RunContinuationsAsynchronously),Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Fixture(bool duplicate=false,string? bodyOverride=null)
        {
            Directory.CreateDirectory(Profile);Directory.CreateDirectory(Path.Combine(Catalog,"manifests"));
            for(int family=0;family<6;family++)
            {
                string prefix="set-"+(char)('a'+family);var manifest=new JsonObject();
                for(int number=0;number<12;number++)
                {
                    string name="mouse-"+number.ToString("D3",System.Globalization.CultureInfo.InvariantCulture),id=prefix+":"+name;
                    string body=bodyOverride??"<circle cx=\""+(6+family+number*.01).ToString("0.00",System.Globalization.CultureInfo.InvariantCulture)+"\" cy=\"8\" r=\"3\" fill=\"currentColor\"/>";bodies[id]=body;
                    string escaped=JsonEncodedText.Encode(body,JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString();string canonical="{\"body\":\""+escaped+"\",\"hFlip\":false,\"height\":16,\"left\":0,\"rotate\":0,\"top\":0,\"vFlip\":false,\"width\":16}";
                    string fingerprint=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));manifest[name]=fingerprint;Fingerprints[id]=fingerprint;
                }
                string path=Path.Combine(Catalog,"manifests",prefix+".json.gz");string raw=manifest.ToJsonString();if(duplicate&&family==0)raw=raw[..^1]+",\"mouse-000\":\""+Fingerprints[prefix+":mouse-000"]+"\"}";Gzip(path,raw);
                entries[prefix]=new JsonObject{["name"]="Fixture "+prefix,["author"]=new JsonObject{["name"]="Fixture authors"},["license"]=new JsonObject{["spdx"]="MIT",["title"]="MIT",["url"]="https://example.invalid/license"},["license_text"]="Copyright performance fixture",["notices"]=new JsonArray(),["provenance"]=new JsonObject(),["current_policy"]=new JsonObject(),["icons_count"]=12,["icons_manifest"]=prefix+".json.gz",["icons_sha256"]=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)))};
            }
            Gzip(Path.Combine(Catalog,"registry.json.gz"),new JsonObject{["schema"]=1,["iconify_revision"]="perf-fixture",["collections"]=entries.DeepClone()}.ToJsonString());
        }
        internal HttpClient Client()=>new(new Handler(async(request,token)=>
        {
            Interlocked.Increment(ref Requests);Assert.Equal("https",request.RequestUri!.Scheme);Assert.Equal("api.iconify.design",request.RequestUri.Host);if(Offline)throw new HttpRequestException("offline fixture");
            JsonObject data;
            if(request.RequestUri.AbsolutePath=="/collections")
            {
                Interlocked.Increment(ref MetadataRequests);MetadataEntered.TrySetResult();if(BlockMetadata)await MetadataRelease.Task.WaitAsync(token);
                data=(JsonObject)entries.DeepClone();if(ChangeLicense is not null)data[ChangeLicense]!["license"]!["title"]="Changed";
                if(AllLicensesChanged)foreach(var entry in data)entry.Value!["license"]!["title"]="Changed";
            }
            else
            {
                if(Interlocked.Increment(ref SourceRequests)>=3)ThreeSources.TrySetResult();string prefix=request.RequestUri.AbsolutePath.Trim('/')[..^5];string query=request.RequestUri.Query.TrimStart('?');string names=Uri.UnescapeDataString(query.Split('&').Single(part=>part.StartsWith("icons=",StringComparison.Ordinal))[6..]);var wanted=names.Split(',');Interlocked.Add(ref RequestedIcons,wanted.Length);
                int current=Interlocked.Increment(ref Active),prior;do{prior=Volatile.Read(ref Maximum);if(prior>=current)break;}while(Interlocked.CompareExchange(ref Maximum,current,prior)!=prior);
                if(current==4)FourActive.TrySetResult();
                try
                {
                    if(BlockSources&&prefix!=EarlySourcePrefix)try{await Release.Task.WaitAsync(token);}catch(OperationCanceledException){Interlocked.Increment(ref Cancelled);throw;}
                    var icons=new JsonObject();foreach(string name in wanted){string id=prefix+":"+name;icons[name]=new JsonObject{["body"]=id==ChangeSource?"<path d=\"M0 0h8v8z\"/>":bodies[id]};}data=new(){["prefix"]=prefix,["icons"]=icons};
                }
                finally{Interlocked.Decrement(ref Active);}
            }
            return new HttpResponseMessage(HttpStatusCode.OK){RequestMessage=request,Content=new StringContent(data.ToJsonString(),Encoding.UTF8,"application/json")};
        }));
        private static void Gzip(string path,string content){using var file=File.Create(path);using var zip=new GZipStream(file,CompressionLevel.SmallestSize);zip.Write(Encoding.UTF8.GetBytes(content));}
        public void Dispose(){Release.TrySetResult();MetadataRelease.TrySetResult();string full=Path.GetFullPath(root),temp=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;if(!full.StartsWith(temp,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(full).StartsWith("HaloBatteryIconifyPerf-",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe fixture cleanup.");if(Directory.Exists(full))Directory.Delete(full,true);}
    }
}
