using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class ReceiverPushAdapters
{
    private static Task<IReadOnlyList<Snapshot>> RunSourceScenarioAsync(string module,string test)=>module switch
    {"eweadn"=>RunEweadnSourceAsync(test),"eweadn_ydx"=>RunYdxSourceAsync(test),"ajazz"=>RunAjazzSourceAsync(test),_=>throw new InvalidDataException(test)};
    private static JsonElement[] EweadnEntries(int vid=0x089d,int pid=0x062f)=>new[]{(0,1,2),(1,1,6),(1,12,1),(1,0xff00,0),(2,0xff01,16)}
        .Select(s=>Entry(pid,$"ew-{s.Item1}-{s.Item2:x4}-{s.Item3:x2}",s.Item2,s.Item3,s.Item1,"Wireless-Receiver",vid)).ToArray();
    private static async Task<IReadOnlyList<Snapshot>> RunEweadnSourceAsync(string sourceTest)
    {
        var f=new Fixture("eweadn");var p=new EweadnProvider(f,f.Clock);var rows=new List<Snapshot>();
        async Task One(){rows.Add(await Poll(f,p));Assert.Equal(new ushort[]{0x089d,0x088d},f.EnumerationCalls);Assert.Empty(f.Steps);Assert.Equal(0,f.Opens);}
        switch(sourceTest.Split('.').Last())
        {
            case "test_wrong_or_missing_vendor_usage_is_never_opened":
                foreach(var change in new(string Key,object?Value)[]{("usage",17),("usage",null),("usage_page",1),("vendor_id",0x1234),("product_id",0x1234)})
                {f.Entries=[Change(EweadnEntries()[4],change.Key,change.Value)];await One();}break;
            case "test_wired_transport_is_held_even_with_matching_collection":f.Entries=EweadnEntries(0x088d,0x062e);await One();break;
            case "test_no_expected_receiver_collection_means_no_open_or_write":f.Entries=EweadnEntries()[..4];await One();break;
            case "test_no_receiver_gives_nothing":f.Entries=[];await One();break;
            default:throw new InvalidDataException(sourceTest);
        }
        return rows;
    }
    private static JsonElement YdxEntry(int collection=3,string instance="first")=>Entry(0x026f,$@"\\?\hid#vid_04f3&pid_026f&mi_01&col0{collection}#8&{instance}&0&000{collection-1}#{{hid}}",10,0,1,vid:0x04f3);
    private static Fixture YdxFixture()
    {
        var f=new Fixture("eweadn_ydx"){Entries=[YdxEntry(3),YdxEntry(4)]};
        foreach(string instance in new[]{"first","second"})
        {
            string input=Convert.ToHexString(PathBytes(YdxEntry(3,instance).GetProperty("path"))),feature=Convert.ToHexString(PathBytes(YdxEntry(4,instance).GetProperty("path")));
            f.YdxCaps[input]=new(32,0,0);f.YdxCaps[feature]=new(0,0,32);
            f.Descriptors[input]=Convert.FromHexString("060A000900A10185047508951F8102C0");
            f.Descriptors[feature]=Convert.FromHexString("060A000900A1017508951F8505B1028506B102C0");
        }
        return f;
    }
    private static async Task<IReadOnlyList<Snapshot>> RunYdxSourceAsync(string sourceTest)
    {
        var f=YdxFixture();var p=new EweadnYdxProvider(f,f.Clock,monotonicSeconds:f.Monotonic);var rows=new List<Snapshot>();
        async Task One(EweadnYdxProvider?provider=null){rows.Add(await Poll(f,provider??new EweadnYdxProvider(f,f.Clock,monotonicSeconds:f.Monotonic,legacyDescriptor:f.Legacy)));Assert.Equal(new ushort[]{0x04f3},f.EnumerationCalls);}
        switch(sourceTest.Split('.').Last())
        {
            case "test_strict_target_gate_excludes_wired_other_vid_and_os_collections":
                foreach(var change in new(string Key,object Value)[]{("product_id",0x026e),("vendor_id",0x1234),("interface_number",0),("usage_page",1),("usage",1)})
                {f.Entries=[Change(YdxEntry(3),change.Key,change.Value),Change(YdxEntry(4),change.Key,change.Value)];await One();Assert.Empty(f.Steps);}break;
            case "test_ambiguous_duplicate_or_missing_roles_never_query":
                f.Entries=[YdxEntry(3)];await One();Assert.Empty(f.Steps);
                f.Entries=[YdxEntry(3),YdxEntry(4),YdxEntry(5)];await One();Assert.Empty(f.Steps);
                f.Entries=[YdxEntry(3),YdxEntry(4)];f.YdxCaps[Convert.ToHexString(PathBytes(YdxEntry(4).GetProperty("path")))]=new(32,0,0);await One();Assert.Equal(2,f.CapsCalls);break;
            case "test_native_wrong_lengths_both_roles_or_output_never_query":
                // Source bool metadata is unrepresentable in HidReportLengths;
                // project True to a rejected negative sentinel, never int1.
                foreach(var caps in new[]{new HidReportLengths(32,0,32),new(64,0,0),new(32,1,0),new(-1,0,0),new(-1,0,0)})
                {f.YdxCaps[Convert.ToHexString(PathBytes(YdxEntry(3).GetProperty("path")))]=caps;await One();Assert.Equal(1,f.CapsCalls);Assert.Equal(0,f.DescriptorCalls);}break;
            case "test_invalid_native_caps_do_not_fall_back_to_legacy_descriptor":
                f.YdxCaps[Convert.ToHexString(PathBytes(YdxEntry(3).GetProperty("path")))]=new(64,0,0);await One();Assert.Equal(1,f.CapsCalls);Assert.Equal(0,f.DescriptorCalls);break;
            case "test_native_cached_metadata_without_descriptor_support":await One();Assert.Equal(2,f.CapsCalls);Assert.Equal(0,f.DescriptorCalls);break;
            case "test_legacy_complete_descriptor_fallback":f.Legacy=true;await One();Assert.Equal(0,f.CapsCalls);Assert.Equal(2,f.DescriptorCalls);break;
            case "test_stale_queue_is_drained_before_feature_query":
                f.Stale=new(new[]{YdxReport(99),YdxReport(98)});await One();Assert.Equal(4,f.NativeReads.Count);Assert.Empty(f.Stale);break;
            case "test_continuously_filled_queue_is_bounded_and_never_queries":
                f.Stale=new(Enumerable.Range(0,40).Select(_=>YdxReport()));await One();Assert.Equal(8,f.Stale.Count);Assert.Equal(32,f.NativeReads.Count);Assert.Empty(f.Queried);break;
            case "test_open_query_or_read_failure_closes_every_opened_handle":
                foreach(string failure in new[]{"open","get","read"}){f.Fail=failure;await One();}
                Assert.Equal(1,f.FailedOpens);Assert.Equal(f.Opens,f.Closes);break;
            case "test_unknown_charge_remains_known_false_and_offline_drops_level":
                f.Replies=new(new[]{YdxReport(charge:255)});await One();f.Replies=new(new[]{YdxReport(online:0)});await One();break;
            case "test_silence_and_garbage_have_one_shared_bounded_poll_budget":
                f.Replies=new(new[]{new byte[32]});await One();Assert.InRange(f.MonoNow,0,1.6);Assert.Empty(f.Queried.Except(new[]{Convert.ToHexString(EndgameReceiverPath(PathBytes(YdxEntry(3).GetProperty("path"))))}));break;
            case "test_two_interleaved_receivers_never_mix_collection_roles":
                f.Entries=[YdxEntry(3),YdxEntry(4,"second"),YdxEntry(4),YdxEntry(3,"second")];f.Replies=new(new[]{YdxReport(),YdxReport(90)});await One();Assert.Equal(4,f.Opens);Assert.Equal(2,f.Queried.Count);break;
            case "test_enumeration_duplicates_do_not_create_duplicate_roles":f.Entries=[YdxEntry(3),YdxEntry(4),YdxEntry(3),YdxEntry(4)];await One();Assert.Equal(2,f.Opens);break;
            case "test_late_status_cannot_turn_cached_level_into_a_fresh_observation":
                await One(p);f.MonoNow=0;f.MonoStep=0;f.OpenLatency=.4;f.ReadLatency=.8;f.Replies=new(new[]{YdxReport(90)});f.UnexportedRead=true;await One(p);
                Assert.Equal(new[]{Convert.ToHexString(PathBytes(YdxEntry(3).GetProperty("path")))+":32:0",Convert.ToHexString(PathBytes(YdxEntry(3).GetProperty("path")))+":32:100"},f.NativeReads);Assert.Equal(7,f.Steps.Count);Assert.Single(p.SnapshotState().Last);Assert.Equal(70,p.SnapshotState().Last.Single().Value.Level);break;
            case "test_cache_and_status_count_are_bounded_and_unplugged_keys_are_pruned":
                f.Entries=Enumerable.Range(0,257).SelectMany(n=>new[]{YdxEntry(3,n.ToString(System.Globalization.CultureInfo.InvariantCulture)),YdxEntry(4,n.ToString(System.Globalization.CultureInfo.InvariantCulture))}).ToArray();
                f.MonoStep=0;int calls=0;
                var expectedGroups=f.Entries.Chunk(2).OrderBy(pair=>Convert.ToHexString(EndgameReceiverPath(PathBytes(pair[0].GetProperty("path")))),StringComparer.Ordinal).Take(256).ToArray();
                var patched=new EweadnYdxProvider(f,f.Clock,monotonicSeconds:f.Monotonic,readOverride:(entries,deadline,left)=>
                {
                    Assert.Equal(2,entries.Count);Assert.Equal(1.5,deadline);Assert.Equal(256-calls,left);
                    Assert.Equal(expectedGroups[calls].Select(e=>Convert.ToHexString(PathBytes(e.GetProperty("path")))),entries.Select(e=>Convert.ToHexString(e.Path)));
                    Assert.Equal(EndgameReceiverPath(entries[0].Path),EndgameReceiverPath(entries[1].Path));Assert.All(entries,e=>Assert.Equal(0x04f3,e.VendorId));
                    calls++;return new(false,(70,false,true,true));
                });
                await One(patched);Assert.Equal(256,calls);Assert.Equal(256,patched.SnapshotState().Last.Count);Assert.Equal(0,f.Opens);Assert.Empty(f.Steps);
                f.Entries=[];await One(patched);Assert.Equal(256,calls);Assert.Empty(patched.SnapshotState().Last);break;
            case "test_no_receiver_or_enumeration_failure":f.Entries=[];await One();f.FailEnumeration=true;await One();Assert.Empty(f.Steps);break;
            default:throw new InvalidDataException(sourceTest);
        }
        return rows;
    }
    private static JsonElement[] ReceiverEntries(int pid=0x5c2f,string prefix="rx")=>new[]{(0,1,2),(1,12,1),(2,0,0),(1,1,6)}
        .Select(s=>Entry(pid,$"{prefix}-{s.Item1}-{s.Item2:x4}-{s.Item3:x2}",s.Item2,s.Item3,s.Item1,"Wireless-Receiver")).ToArray();
    private static JsonElement[] WiredEntries()=>new[]{(0,1,2),(1,1,6),(1,12,1),(1,0xffef,0),(2,1,0)}
        .Select(s=>Entry(0x5d2e,$"cb-{s.Item1}-{s.Item2:x4}-{s.Item3:x2}",s.Item2,s.Item3,s.Item1,"AJAZZ AJ179 V2 MAX")).ToArray();
    private static void ConfigureCollections(Fixture f,JsonElement[] entries,byte[][]?replies=null,string answer="rx-2-0000-00",byte[]?feature=null)
    {foreach(var e in entries){string path=Convert.ToHexString(PathBytes(e.GetProperty("path")));bool accepts=path==Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(answer));f.Collections[path]=new(accepts?replies??new[]{AjazzInfo()}:[],accepts,feature);}}
    private static async Task<IReadOnlyList<Snapshot>> RunAjazzSourceAsync(string sourceTest)
    {
        string name=sourceTest.Split('.').Last();var f=new Fixture("ajazz"){Entries=ReceiverEntries()};ConfigureSourceLengths(f,sourceTest);ConfigureCollections(f,f.Entries);
        var p=new AjazzProvider(f,f.Clock,f.Metadata);var rows=new List<Snapshot>();
        async Task One(bool experimental=false)
        {
            rows.Add(await Poll(f,p,experimental));
            var enumCalls=f.EnumerationCalls.ToArray();Assert.Equal(0x249a,enumCalls[0]);
            if(enumCalls.Length>1)Assert.Equal(0x248a,enumCalls[1]);
            if(enumCalls.Length>2)Assert.Equal(0x3151,enumCalls[2]);
            int sourceCount=name switch
            {
                "test_the_collection_that_takes_the_write_is_remembered" or "test_silence_keeps_the_last_level_greyed_out" or "test_silence_after_the_keep_window_falls_back_to_no_link"=>rows.Count==1?1:2,
                "test_silence_on_the_first_poll_shows_a_greyed_no_link_icon" or "test_the_cable_answers_while_the_wireless_link_is_down" or "test_the_cable_alone_shows_the_mouse_while_it_charges"=>2,
                "test_other_pids_are_ignored" or "test_no_receiver_gives_nothing" or "test_kysona_is_not_opened_even_with_valid_vendor_collections" or "test_the_fifth_collection_is_reached_on_the_8k_receiver" or "test_the_aj159_pros_8k_receiver_is_read" or "test_the_kysona_uranus_is_read_on_the_same_family" or "test_the_captured_reply_shows_70_with_charging_unknown" or "test_only_status_report_05_is_requested"=>3,
                _=>1
            };
            Assert.Equal(sourceCount,enumCalls.Length);
        }
        void Replies(params byte[][] data)=>f.Collections[Convert.ToHexString("rx-2-0000-00"u8)].Replies=new(data);
        switch(name)
        {
            case "test_the_captured_level_is_read_and_the_apps_own_read_is_sent":case "test_the_receiver_wins_while_it_answers":
                if(name=="test_the_receiver_wins_while_it_answers"){f.WiredEntries=WiredEntries();ConfigureCollections(f,f.WiredEntries,new[]{AjazzInfo(90)},answer:"unused");}
                await One();break;
            case "test_an_announcement_alone_is_enough":Replies(Announce());await One();Assert.Equal(5,f.NativeReads.Count);break;
            case "test_the_charging_reply_shows_charging":Replies(AjazzInfo(56,0));await One();break;
            case "test_junk_before_the_answer_is_skipped":var junk=Announce();junk[1]=0;Replies(junk,AjazzInfo());await One();break;
            case "test_an_announcement_on_the_wireless_link_is_not_charging":Replies(AjazzInfo(56,0));await One();Replies(Announce(74));await One();break;
            case "test_an_info_behind_an_announcement_wins":Replies(AjazzInfo(56,0));await One();Replies(Announce(74),AjazzInfo());await One();Assert.Equal(2,f.NativeReads.Count);break;
            case "test_the_collection_that_takes_the_write_is_remembered":await One();Assert.Equal("rx-2-0000-00"u8.ToArray(),p.SnapshotState().Chosen);await One();Assert.Single(f.NativeCalls);Assert.Equal(1,f.Collections[Convert.ToHexString("rx-1-000c-01"u8)].Opens);break;
            case "test_silence_keeps_the_last_level_greyed_out":case "test_silence_after_the_keep_window_falls_back_to_no_link":
                await One();f.Clock.Now+=name=="test_silence_keeps_the_last_level_greyed_out"?60:301;foreach(var col in f.Collections.Values)col.Replies.Clear();await One();break;
            case "test_silence_on_the_first_poll_shows_a_greyed_no_link_icon":Replies();await One();Assert.Equal(5,f.NativeReads.Count);break;
            case "test_the_cable_answers_while_the_wireless_link_is_down":
                Replies();f.WiredEntries=WiredEntries();ConfigureCollections(f,f.WiredEntries,new[]{AjazzInfo(80,0)},"cb-2-0001-00");await One();break;
            case "test_the_cable_alone_shows_the_mouse_while_it_charges":
                f.Entries=[];f.WiredEntries=WiredEntries();ConfigureCollections(f,f.WiredEntries,new[]{AjazzInfo(64,0)},"cb-2-0001-00");await One();break;
            case "test_the_output_length_probe_puts_the_answering_channel_first":await One();Assert.Single(f.NativeCalls);break;
            case "test_other_pids_are_ignored":f.Entries=ReceiverEntries(0x5c30);await One();Assert.Empty(f.Steps);break;
            case "test_no_receiver_gives_nothing":f.Entries=[];await One();Assert.Empty(f.Steps);break;
            case "test_kysona_is_not_opened_even_with_valid_vendor_collections":
                f.AltOnly=true;
                // The policy source has no product_string key.
                f.Entries=[Json("{\"product_id\":20529,\"usage_page\":65535,\"usage\":2,\"path\":{\"hex\":\"68 65 6c 64\",\"length\":4,\"python_type\":\"bytes\"},\"interface_number\":2}")];
                await One();Assert.Empty(f.Steps);break;
            case "test_the_fifth_collection_is_reached_on_the_8k_receiver":
                f.Entries=new[]{(1,1,6),(1,12,1),(1,1,128),(1,0xffff,1),(2,0xffff,2)}.Select(s=>Entry(0x402d,$"k8-{s.Item1}-{s.Item2:x4}-{s.Item3:x2}",s.Item2,s.Item3,s.Item1,"AJAZZ 2.4G 8K")).ToArray();
                ConfigureCollections(f,f.Entries,[],"unused",new byte[]{5,0,0,75,1,1,1,2});await One(experimental:true);Assert.Single(f.NativeCalls);Assert.Equal(new ushort[]{0x249a,0x248a,0x3151},f.EnumerationCalls);Assert.Equal(2,p.SnapshotState().Alt.Count);break;
            case "test_the_aj159_pros_8k_receiver_is_read":case "test_the_kysona_uranus_is_read_on_the_same_family":case "test_the_captured_reply_shows_70_with_charging_unknown":case "test_only_status_report_05_is_requested":
                bool kysona=name=="test_the_kysona_uranus_is_read_on_the_same_family";f.AltOnly=true;
                f.Entries=[Entry(kysona?0x5031:0x402d,"alt-vendor",0xffff,2,2,kysona?"2.4G Wireless Mouse":"AJAZZ 2.4G 8K")];
                byte[] feature=name=="test_the_captured_reply_shows_70_with_charging_unknown"?new byte[]{5,0,0,70,1,0,1,2,0,0,0,0}:name=="test_only_status_report_05_is_requested"?new byte[8]:new byte[]{5,0,0,75,1,1,1,2};feature[0]=5;
                ConfigureCollections(f,f.Entries,[],"unused",feature);
                bool patchedPolicy=kysona||name=="test_the_aj159_pros_8k_receiver_is_read";
                await One(experimental:patchedPolicy);Assert.Equal(new ushort[]{0x249a,0x248a,0x3151},f.EnumerationCalls);
                if(patchedPolicy)Assert.Equal(2,p.SnapshotState().Alt.Count);
                if(kysona)
                {
                    // Diagnostic data must never enable ordinary release polling.
                    f.ResetTrace();Assert.Empty(await p.PollAsync());Assert.Empty(f.Steps);
                }
                break;
            default:throw new InvalidDataException(sourceTest);
        }
        return rows;
    }
}
