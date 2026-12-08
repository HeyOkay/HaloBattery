# HaloBattery v2.0 Migration Handoff (Python РІвЂ вЂ™ C# / .NET 10 + WinUI 3)

LATEST COMPLETED STAGE 4.4 (2026-12-09; supersedes historical stop notes below)
Implementation and D-only local verification complete. No pending operations.
Stop BEFORE commit/push/tag/signing request/release; wait for user review.
Evidence D:/Ai/Codex/2026-12-09/halobattery-stage44-release, handoff.json there.
Final publish-verified/HaloBattery.exe SHA
70B2043D627E0B755780584DC33464253D878A21899ED4D5653A446A9DC91257,
47,537,664 bytes, version2.0.0, stable update channel, one EXE, CLR RVA/size0.
Stock HID SHA73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2.
473 payload files; all472 non-EXE files identical to accepted runtime-soak base.
Final packages in release-final/: stable ZIP/setup/SHA256SUMS, unsigned local.
Release and AOT0errors/0warnings; 5247passed/0failed/0skipped, baseline5181names
and multiplicities preserved, golden28659/28659 both orders/0pending.
Full docs/migration/phase4-stage4-installer-and-release.md contains file inventory,
hashes, receipts, limitations and manual production-release checklist.

Runtime/visual/providers/memory frozen except proven updater compatibility:
native UI resource allowlist; strict canonical v1.18 terminal-journal bridge;
explicit generated channel; existing matching installed DisplayVersion only.
ZIP bridge intentionally leaves old _internal/staging; installer removesPython.
989 frozen baseline:988identical, sole authorized updater channel line in
TrayApplication.SettingsParity.cs. Gen0/ThreadsToKeepAlive unchanged.

Installer AppId unchanged, folder choice visible. Automatically closes verified
target parent/child through pinned path/PID/HWND+bounded session-end messages;
no force, broadcast, input or foreground activation. Live installed native repair
PASS Exit0 before copy. D isolated clean/upgrade/probe/uninstall all complete;
clean raw receipt's early uninstaller self-deletion check resolved ONLY by
post-uninstaller-completion.json, without repeating completed install/repair.
Upgrade v1.18 copy was NOT running: unconditional old set_app_id would touchreal
HKCU. Legacy close inspected statically only. Normal integrations compiled and
tested structurally, not executed. Test-only isolated setup must not ship.
Installed probe Exit0,42module samples,0forbidden; Flow10022%,GameSir100%,
S24+51%lastreported/offline. All testprocessesclosed. Desktop8056baselinedfiles
and protected registry snapshots unchanged; hiddenGit534outsideoldbaseline.

SignPath secrets/policies/permissions preserved; Python tools ported to PS.
Four YAML workflows/51shellblocks and15PSscripts validated, no GitHub run.
Actual signing pending external config sync and production cert pin (empty).
Do not rerun completed builds/captures/live checks without concrete new cause.

LATEST COMPLETED GENERAL EXIT PASS (2026-12-08, historical candidate)
General-only in-scroll Exit/noShadow DONE; stopbefore4.4. No pendingoperations.
Exact EXE D:/Ai/Codex/2026-12-08/halobattery-general-exit/publish-candidate/HaloBattery.exe
SHA9D1145ED356366EFB6DD109A764D097DB84FCA5AC6599C0383FF3453C7B9F892,
47448064bytes/version2.0.0/oneEXE/PECLR0/stockHID73216E18/nooverride.
GeneralexistingScrollhostGrid AutoCards+StarExit,MinHeightactualViewportHeight;
updatebeforeLayoutPagewidth-earlyreturnusescurrentpageHostsactualretainedscroll.
No fixedHeight/overlay/outerfooterrow. Allpagespadding36 restored. Exitoldstyle/
spotlight/Quit/right36bottom28;pageownedretirement. Generalbottomoverscrollanchor
includesbutton(noanimationtimingchange). DeletedFloatingExitShadow.cs +oldFloating
QAfile; allshadowgraphrefsremoved. NewUI-onlyGeneralExitChecks endpoint. Four
oldUIfixtureassertionsupdated,Core/Tray/Hostuntouched.
GeneralhasnoAdvancedexpander;short900/longlow560DIP caseusesexistingcards. QA
skipsNavigateonsamepage/theme,doesnotcallminheightsync,provesactualsameGridresize.
FinalRelease0/0(38.79s),full5159/0/0(1m50),all5159exactnamespreserved,golden28659
bothorders/0pending,AOT0/0/noIL. Evidence rootabove live-general-exit/receipt.json
PASS200gates/16layouts/8WGC/0FGevents/0nativeinput/0forbiddenparent. BothGrididentities
stabletall->low,MinHeight/Viewport828.8->488.8. Other5tabsExitcount0. Actualbutton
Quitparent40328+child42104Exit0. Settings35516unload45.2315sExit0(pinned+authagree).
Parentidle16.45MiBPrivate/WS11.39/h327/GDI286/USER111. Alltestprocessesclosed.
All8WGC viewed: tallGeneralExitbottom/noShadow,lowmiddleExitoffscreen,lowendExit
belowlastcard,Aboutnone.125% native1584x1117tall/1584x692low,nostagingresample.
source-boundary.json PASS763baseline/12allowedUIchanges(2removed)+1newQA;600
Core/Tray/Hostbyteidentical. review.json sixanimationmethods+5filesunchanged.
ui-before.json.gz storesrawbase64 originals;visual-review/captures/layouts receipts.
Detailed docs/migration/phase4-stage3c-general-exit.md,mainreportpointerupdated.
NoDesktop/profile/installer/push/tag/release. Previousfloatingpassbelowhistorical.
No furtherworkrequired. Respondsummary,newSHA,8shotpaths/manualcommand;stop4.4.

LATEST COMPLETED FLOATING EXIT PASS (2026-12-08, authoritative candidate)
Settings-only floatingExit DONE and verified; stopbefore4.4. No pendingoperations.
Exact EXE D:/Ai/Codex/2026-12-08/halobattery-floating-exit/publish-candidate/HaloBattery.exe
SHA7231B421079E5CD6824808BA9AC6EA49CFBFE664DA52E32400A84E9E2D6A3A32,
47452160bytes/version2.0.0/oneEXE/PECLR0/stockHID73216E18/nooverride.
RemovedinternalAutofooterrow, fullScrollheight, nofill/gradient;all6tabsExit
right36/bottom28,96DIPcontentpadding,old30DIPpill/colors/commandunchanged.
OffscreenRoundedRectShapeVisual->VisualSurface alphaMask CompositionDropShadow
blur12/offsetY3/opacitydark.34light.22. Decorativehostsiblingfalse/buttontrue/
nullbackgroundoverlay=>realhitpass. OwnedUIthreadgraphreleasedrefresh/unload/close.
Only7existingUIcodefiles changed+2newUI files;761baselinefiles audited,754
unchanged, including allCore/Tray/Host files. MainWindowtwoASCIIedits byte-reversed tooriginalSHA;
source-boundary-byte-verified.json PASS (initialtextcomparisonfalseencodingartifact
retained). NewUI-onlyQA endpoint;parentalreadyforwardsfeature-parity unmodified.
Finalbuild0/0(28.18s),full5159/0/0(1m46),baseline5159 exactpreserved,
golden28659bothorders/0pending,finalAOT0/0/noIL. InitialCsWinRT1028 fixedpartial.
Evidence root above: live-floating-exit-controlled/receipt.json PASS200gates/
14layouts/all6tabsendboththemes/4originalWGC1584x1117at125%; actualButtonPeerQuit
parent41236/child48436Exit0; exactSettings3772unload45.243sExit0. 0FGevents/
0nativeinput/0forbiddenparent; idle15.50MiBPrivate/WS10.16MiB/h325/GDI286/USER111.
All4framesviewed: shadowvisibleunclipped/contentunderbutton/nohorizontalfooter,
endlastcardclearance>=37.6DIP. images dark/light-advanced-middle/end.png inlive...
visual-review.json +captures.json/rawDDec07stagingbyteexact originals retained.
FirstliveattemptinvalidforeignPID16276foregroundchange, gracefulExit0, nofailure
attributedproduct; originalreceiptpreserved. No CUA/input/focus/forcedGC/Strings.
FinalSHA/CIM0 checked,alltestprocessesclosed. No Desktop/workprofile/installer/
push/tag/release. Detailedreport docs/migration/phase4-stage3c-floating-exit.md.
No furtherworkrequired; answerwithsummary/newSHA/4shotpaths/demo command,stop4.4.

LATEST COMPLETED CURSOR PASS (2026-12-08, authoritative current candidate)
IDC_WAIT-only follow-up DONE; stop before4.4. No pending question/operation.
Exact EXE D:/Ai/Codex/2026-12-08/halobattery-cursor-fix/publish-cursor/HaloBattery.exe
SHA256 D1D4C1B9F37F05BA952E01AB7726D2F0684B9B0E6C55DAC028E6D9E4C2DCC348,
47410688 bytes. Stock HID73216E18..., oneEXE/PECLR0/nooverride.
Cause: allsurfaceclassCursor0 and noWM_SETCURSOR allowed inheritedWAIT;
no productionWAIT setter. Shared checkedArrow class, ownedHTCLIENT handled1,
actualcoordinates Arrow/IBeam onlyEditBounds. BackdropEX_TRANSPARENT/HTTRANSPARENT
asexplicituserrequirement; coordinator/hint samepassthrough. No renderer/motion
or shadowprofile/Settings/provider/memorypolicy changes. Existing stocknoise
keeps body hittable; missing-noise fallback not redesigned.
Final Release0/0 (29.74s), serialized5159/0/0 (3m2), all5142 names/multiplicities
preserved+17newcases, golden28659bothorders/0pending. InitialQA JsonArray
IL2026/3050 fixed via Add((JsonNode)result); finalAOT0/0, no suppressions.
Evidence root above: live-cursor/receipt.json PASS/controltrue/14stages69gates/
0FGevents/nativeinput0/0forbidden/parentExit0; actualownerthreadWndProc seedsWAIT
thenobservesArrow/IBeam/class/hit-test and finallyrestoresprior. No input/CUA/focus.
Settings exactsameEXE/pinned+authenticatedExit0 at45.24697s. Idle closed15s18.25MiB
Private/GDI287/USER116;afterSettings20.79MiB/sameGDIUSER. Equalhierarchiesh332/
GDI293/USER129 bothrounds. probe-cursor PASS/validJSON/Exit0/0forbidden/exactSHA.
OLDroot/validation-cursor-fix Verified1661/222assets/22locales/842matrix/isolation.
Scoped oldfreeze23/24 unchanged; soleintended NativeApplicationQAcase reconciled
exactwholefile in frozen-qa-reconciliation.json. Originalrawfalse retained.
Readonlyreview confirms raster/motion/ShowHide/viewport unchanged. Stage report
updated at docs/migration/phase4-stage3c-single-exe-skia-tray-ui.md with actual
checks/limits/newlaunchcommand. Alltestprocessesclosed (CIM0),finalSHAconfirmed.
No Desktop/workprofile/installer/push/tag/release. Do not replay completed checks.

LATEST COMPLETED NARROW PASS (2026-12-08, authoritative over notes below)

User request attachment73667c86: ONLY shared shadow per actual1.18 context menu
and smooth transitions per4.2. Border/grain/text/fractional bars/Settings frozen.
Implemented and VERIFIED; stopbefore4.4. Full migration parity not automatically
accepted. No source work, build, capture, question or operation remains pending.

Exact final EXE NEWroot/publish-native-shadow/HaloBattery.exe SHA256
13698DA88249410FED5A54D8DC07F1A134CD795CA38AE6A465AC0F96347607C6,
47384064bytes. Release0/0(34.99s),NativeAOT0/0,full5142/0/0(1m46),
tests/shadow-native-full.trx. Allprevious5104 logicalcases retained, one genuine
shadow-test rename explicitlymapped baseline5104-mapped-preservation.json;
rawnamecomparisonpreserved.24frozenchecksPASSincluding3199charPrepareRaster.
OLDroot/validation-native-shadow Verified1661/222/22/842/golden28659bothorders/
0pending/oneEXE/PECLR0/stockHID73216E18... . No source changes after finalbuild.

Root cause shadow: CPU overlay DUPLICATED already-present nativeDWM shadow.
Actual1.18dark/light WGC+background usermanualopens completed; isolatedDcopy,
all1475Desktop runtime hashes and checked startupregistry entries unchanged.
SameA25native-onlyAB matched118, so sharedNativeDwmShadowProfile now usesnative
backdrop visual, thirdHWND is transparent NO-DIB coordinator. Hintsno mainshadow.
Native internalradius/sigma/offset/alpha=NULL(system-owned), not guessed28/8/66.
Finalgray4cells shadow-coordinator-gray PASSED, fouraxes118RMS.223-.511A8 below
quantization; direct488050exteriorpixels equalA25two-HWNDnativeonlyexactly.
Day/menu within1RGBcode. Finalmeasuredtable/proof/4xcrops atshadow-audit/
final-coordinator-analysis/final-conclusion.md. No phantomCPUshadowfallback.

Transitions: HDWPbatchedgeometry/show/hide, all-zero pixels before reveal,
terminalt1/zero beforehide, explicitULWSIZE fixes initiallyblankCPUoverlay,
boundedlatestDay waitsforexit and resumesSAME3HWNDs. No recurringtimer/pool.
live-native-shadow rawPassedtrue/Controlledtrue/0events/0forbidden/AppExit0,
all30switches+14sequences+Settings45.0857sExit0 (pinnedhandle+samePID parentagree).
rapid-native-shadow2themesPASSED:queuedat13.62/12.36mswithin167exit, same3HWND,
latestheadsetshown,exitT1beforepresentation;firstnonzero12.15/12.57msafterresume
(169.77/171.07msfromqueuedrequestinclremainingexit). lean-cross-native-shadow
PASSEDlong800ms/no extraQAwhileentry. Alltestprocesses exited0.
native-shadow-animation-review/visual-review.json:225actualframes reviewed,
nativebody/shadowfade together/noisolatedhalo/tail/nakedbackdropobserved.
NativeP50~4.05-4.27/P95max6.17/max13.25ms areSUBMISSION, notpresentationFPS.
WGCgaps25-37.5ms/notall240Hz; lightentry0016CPU74whilebothbody/shadowstillBG,
0017bothvisible =>jointCPU/DWMboundary documented, notexact1refreshproof.
InitialDayzeroMapped19.46ms NOTvisible;firstnonzeroULW30.46ms. No500mswait.

Parentclosed15sPrivate19.50/WS3.05MiB,h340/GDI287/USER116;
afterSettingsPrivate22.60/WS17.74,h344/GDI287/USER116; allidle<30MiB,plateau.
probe-native-shadow PASSED exact13698/stockHID/Exit0/validJSON/0modules1.996s;
realWLmouse75%,Flow25%,Xbox100%,S24lastreported74%offline.
All command sessions collected. No CUA/input/focus/forcedGC/Strings/processkill.
Finalreport docs/migration/phase4-stage3c-single-exe-skia-tray-ui.md rewritten
aroundfinalimplementation/evidence/limits/commands;STATUS+CHANGELOGupdated.
UsermanualtwolegacyopenrequestsDONE, no questionspending. Agentscompleted.
NoDesktopreplacement/workingprofileedit/installer/push/tag/release.
DoNOTrepeatcompletedchecksaftercompaction. Respondwithfinalreport+command;
Final scoped diffcheck/conflict-marker scan passed; final EXE SHA unchanged.
Final successful CIM query confirms 0 running HaloBattery processes. No pending
required work for this narrow pass. Stop here before Stage4.4.

PRECISE LATEST NEXT STEP (2026-12-08, supersedes chronological notes below):
NEWNATIVEPROFILEFINALSTATE: sameA25CPUoffAB4cells33965collectedExit0at
shadow-nativeonly-gray. Measurednative-onlyvsreal118RMSA8all4dark.385/.511/.235/
.503,light.309/.498/.223/.497;Day/Menumax1RGB. Nativeprofilecausallyfixesdouble
shadow, noblurretune. Dayreport shadow-audit/nativeonly-ab-analysis/ hasactual
threeway4x+plots+ab-metrics; nativefade/coordinatorneedfinalcheckbelow.
MenuagentIMPLEMENTEDsharedNativeDwmShadowProfile/transparentShadowCoordinator
NO DIB/SKSurface/memoryDC/CPUshadowpixels; initializedandkeptSLWA0. Same3HWND
geometry/order/lifetime; nativevisualownerBackdrop, hintsnone. OldCPUClearbitmap
onlydiagnostic/tests, runtimeparamsSigma/Alpha/Offsetnull(nativeWindowsowned).
PrepareRasterexact3199charsunchanged;9newtests. Handoffnative-dwm-shadow-applied-
handoff.json SHA F8431D7A858BBA2A867E26E8E7926A3FA8701166DE09A7DF591CD2E0B948C42F.
Sessions42052/30866COLLECTEDExit0: Release34.99s0/0,full5142/0/0(1m46),TRX
tests/shadow-native-full.trx; AOTpublish-native-shadow SHA
13698DA88249410FED5A54D8DC07F1A134CD795CA38AE6A465AC0F96347607C6.
24frozenchecksPASS,frozen-native-shadow.json;OLDroot/validation-native-shadow
Verifiedtrue1661/222/22/842/goldenall/baselinecases/PECLR0/oneEXE/stockHID.
NOWRUNNING session44586 full14/30/Settingsnativeprofilelive atlive-native-shadow
withverify-shadow-motion.ps1. CollectFIRST.Nootherapp/poller/build. SourceFROZEN.
Afterthis MUST finalnewSHArapidqueuedDay(verify-additional-motion -SkipReuse
-SequenceKinds day-exit-reopen -Themes dark,light),leanDarkCross(...cross-day-menu,
dark),new4gray(defaultCustomShadowtrue=>coordinatornativevisual)andprobe. Prior
A25leanCross40412PASSED/controltrue/Exit0, butnewbackendneedsrelevantproof.
BuilderallDdriversready(noapps): additional800ms/7ms/128frameshelperF90637...,
grayAD441...actualShadowHwndnowtransparentbutstilltargetframe;newgraycompare
toA25nativeOnly2HWNDstoestablishcoordnonvisual(sourcehas3HWND). Dayagentwaiting
newgrayresultsforprofile/crops. Menuagentwaitingnew14/rapidforreadonlyvisualaudit.
NeedactualnativeDWMshadowfade/t1notmerelynativemetadata. Parentfirstsubmitted
framealpha0 isNOTvisiblelatency. RetainknownWGCcommitlaghonestlyasbelow.
Finaldocs/status/changelogneedthisactualnewSHA/results. STOPbefore4.4/publish.
CRITICALNEWMEASUREDCAUSE: NEWroot/shadow-final-gray4cellscompleted81996Exit0,
Operationaltrue/Controlledtrue/0errors/0modules/AppExit0. KnownGray192 onwhole
ownedshadowfootprint provesDOUBLESHADOW: backdropALREADYhasnativeDWM1.18-like
shadow, CPUshadowaddssecond. Total-vs118RMSA8darkL/R10.74/top3.09/bottom40.10;
lightL/R8.95/top2.54/bottom39.39. RemovingknownCPUmathematically(native=(total-
CPU)/(1-CPU)) leavesreferenceRMS.23-.71A8(all4axes,boththemes), belowquant2-4A8.
Day/Menu fouraxiswhole11-neighborrays differ<=1RGB(notstrictbyteidentical).
Evidence shadow-audit/final-gray-analysis/final-gray-profiles-and-decomposition.
json +plots/4xstrips. Earlierlowcontrast5F6topbottommatchwasmisleading/different
stageCPUoverlayinvisible; doNOTretuneblur/sigma/alpha basedonwrongbasis.
NEXT: buildagentPREPARINGsameA25QA CustomShadow=false4cellA/B (separategray-ab
driver; no sourcechanges). CPUoffShadowHwnd0 =>actualBackdropowner+EXPLICITderived
bodyinflate80DIPfootprint,notfakeobservedShadowHwnd;2barriers+watchdog. No app
runningnow. AwaitdriverreadythenrootrunA/Bbeforeproddecision. MenuagentONLY
read-onlyproposalsharednativeDWMprofile(nativevisualalready1.18), preserving
border/grain/text/styles anduser3-HWNDcoordinationwithminimaltransparent
shadowcoordinator/noDIBoption. NativeDWMshadowfadeunderSLWA0UNVERIFIED:actual
entry/exitafterABneeded. NOsourceeditswhileABnotdone. Newbuildneededifdefault
CPUshadowdisabled/replaced,soA25isintermediatebutfunctional5133tested.
Full14actualframeauditCOMPLETE: animation-final-review/visual-review.json and
7contactPNGs(all202frames)+2Daycrops7.85Mpix. Noobservedblank/nakedbackdrop/tear;
NOTall-refreshPASS. Darkcrossentrynative327.856..593.846msaftertriggeronly1WGC
frameinside,firstnative0->209gap108.7568ms,p9594.94(target240). ExtraLEANdarkcross
needed(noQpointer/snapshotduring250ms); buildagent800ms/7msstrata128framehelper+
rapidqueuedDaycasepreparing. ExistinglightExitframe0023wholefaintDay2.3921ms
afterzero/.1024msafterretired; next0024clean31.5635msafterzero. Concreteplatform
commit/presentlagnotclaimedexactlyone240Hzrefresh. All14QueuedShows0=>pending
branchliveNOTcoveredyet; pure4testsnotreplace. Buildagentmustfinishrapidcase.
RootfinalA25probePASSED4.888sExit0/JSON/0modules,no repeatunlessnewsourceSHA.
Remainingfinaldocs stilldraft; actualshaderdensityfixnotdonebeyondClear yet.
LATESTAFTERFINALRUN:12460COLLECTEDExit1butactualparentExit0, live-finalcompleted
ALL14sequences/30reuse,Controlledtrue/0FGevents/0modules,allT1/native/WGCgatesPASS.
OnlyfailedrawgateSettingsExitCodeNULLbecauseDdriverdidn'tpinchildProcess.Handle;
NOproductionfailure. BuildagentderivedsamePID8500parentstarted/exitedcode0,
45.0127441s afteridlearm;path/SHAexactA25,UiRunningfalse,atlive-final-derived-
settings-unload.json. Originalreceiptkeptfalseanduntouched;don'trepeat45stest.
Closed15sPrivate19615744/WS2433024/GDI287/USER116;postSettings21671936/WS16355328/
GDI287/USER116. ExactA25probe-finalPASSEDExit0validJSON0modules4.888s; no needrepeat.
RootviewedactualfinaldarkDay/lightgrandchildpostTerminalPNG: contentpresent.
NoHaloappsintendedrunningnow. RemainingONLYDcontrolledshadow4cells +queuedDay
rapidexit/reopen livecase (buildagentwrappers/driverfinishing), andread-only14seq
visual/contactsheet review bymenuagent. No source edits/newbuildneededsofar.
Needfinaldocs/report/SHAcommand/currentmetricsandhonestframegaps beforestop4.4.
FINALBUILDUPDATE: sessions1287/44258COLLECTEDExit0. Release35.47s0/0; full5133/
0/0(1m55),TRXtests/shadow-transition-final-full.trx;AOT0/0 atpublish-final SHA
A25A82663009012F3E6AE745D15CD5BEC257F5F42B45E31FD3D2F49374019C60.
24frozenchecksPASS+OLDroot/validation-shadow-transition-final Verifiedtrue
1661/222/22/842/goldenboth/PECLR0/stockHID/baselinecases. SourcesallFROZEN.
NOWRUNNING session12460 NEWroot/verify-shadow-motion.ps1 full(default14sequences,
30reuse,Settings45sunload) atNEWroot/live-final onexactA25A... . CollectFIRST;
nootherapp/build/probe/legacylaunchwhileactive. Usermanual1.18dark/lightDONE,
bothreferencecopiesclosed, noquestionpending. SourceABIfixtext/chartrestoredas
actualexplicitSIZEonecaseproves. DoNOTrebuildwithoutnewbehaviorchange/reason.
Afterlivefinal: inspectactualPNGsforglyph/chart(nomoreblankoverlay),14T1/native+
WGCframes/groupZorder/flashlimits,resource<=30closed15s+Settingsunload. Runexact
finalprobe(nootherpoller),notold5F6probe. BuildagentD-onlypreparescontrolled
shadowgrayunderlay4cellsandoptionalQUEUED-DAYduring-exitlivecase,notlaunching.
Needall4sidecurrentshadowprofilevalidbackground (oldYouTubeLRunmeasurable),fresh
1x/4xcrops+profilecomparisonactual118dark/light. Finalreport/status/changelog/
handoffstillneedcurrentA25Aresults/commands,newSHA. Stopbefore4.4,no remote.
NEWESTQUEUEDAPPLIED: menuagentqueue+4testsAPPLIED/FROZEN. Handoff
NEWroot/queued-day-applied-handoff.json (A34B96072AAA239A791345D993254C5BF04190E
3837A7D641EFE32F752CC3D3B) supersedesoldNULLsizehandoff/preparedpatch.
NOWRUNNING centralRelease/fulltests session1287 (build-final.log/test-final.log,
tests/shadow-transition-final-full.trx) andNativeAOT session44258 (publish-final.log,
publish-final). CollectbothFIRST. NoownHaloappcurrentlyintendedrunning. Rootmust
thenvalidatebaseline+freezeandexactfinalSHA; runfinal14motion+Settings/resource
afterCPUidle. NewcodebehaviorrequiresFINALcandidatechecks; prior5F6partialcannot
beacceptedforfinalnewSHA. Drivercurrent65D5... null/QPCfixesalreadyready. Buildagent
preparingD-onlycontrolledshadowgray192layeredtransparentunderlay(withWinEvent
targetlifecycle,3smax,ownSHADOWbounds), maybuildexternalhelperofflineonly,no app.
AlsoaskedDoptionalday-exit-reopenactualqueuedlivecase(dismiss-daythenimmediate
otherday,gap<167measured,QueuedShows+1/same3HWND/exitT1beforefreshentry) after14
defaults ifnecessary,retentionmustcover~417ms,explicitbounds/noacqgapPASSclaims.
Rootneedfinal4x/1Dcurrentcontrolledgray fourdirections vsreal118 measuredprofiles,
top/bottomalreadyclosebutLRordinaryYouTubebgtoo dark/dynamic (notclaimall4match).
Noextraretuneauthorizedwithoutnewmeasurements. KeepClearonlysofar.
UPDATEAFTERBELOW: explicitSIZEAOT76682COLLECTEDExit0. Oneactualcase19416collected
Exit0 atNEWroot/live-explicit-size-one,Passedtrue/Controlledtrue/0forbidden,
appExit0. RootVIEWEDdark-day-entry-sequence/post-terminal.png: TEXT/GRAPH/own
noise PRESENT, unlikeblank5F6. ThusNULLSIZEwasactualnativepresentationbug;
explicitSIZEretainedHDWPgeometryandfixedoverlay. Sourcefrozenatthatcheck.
NOWmenagentAUTHORIZEDtoAPPLY queued-day-latest.prepared.patch(11316B SHA2525562D
EAC3B95F872FDF45EFA1E5E46D35BFEC939F7DCB41F0AB84D66EA591)+4tests. Rootawaitfreeze
thenFINALRelease/fulltests/AOT/newSHA/14live+Settings/resource+probe/validation.
No apps/commandscurrentlyrunning;legacybothcapturesdone/closed, no userquestions.
DoNOTredoexplicitSIZEonecaseoroldreferencecaptureunlessconcretenewreason.
1. AOTsession76682 RUNNING builds NEWroot/publish-explicit-size,log
publish-explicit-size.log. CollectFIRST. SourceFROZENwhilecompile. Rootmustrun
ONEday-entry WGC(skipreuse/themesdark/noSettings) beforeanyfullseries.
Critical5F6REGRESSION: actualcompositedDayisBLANKbackground(noCPUtext/chart/own
noise) thoughGroupZorder/rects/Alpha255right. NewABIfix NULLULWdestinationwith
EXPLICITrefSIZEforcontent+shadow,geometrysamebatch. OwnedRasterEvidence added;
two newtestsnotcentralrun. PrepareRasterunchanged. Prior5127passes/probe on5F6
validbutvisualPASSNEVERclaimed. AOTexplicitSIZE needsactualcontentconfirmation.
2. Menuagentread-onlyQUEUEDDAYproposalapprovedONLYAFTERcontentfixconfirmed:
4.2callerwaits167exit/retainsownerforlatestpending;nativecancels/reset0early.
Oneboundedlatestslot(requestQpc),waitterminal0,onedispatchpostresumeSAME3HWNDs;
cancelHide/Dispose/generation,nolongpool. NOTapplied. AgentDdraftonlyduring76682.
3. UsermanualBOTH1.18menuopensCOMPLETED; noquestionpending. Dcopyrun-darkPID8720/
run-lightPID18092capturedandobserverclosed. Actualpre-trigger.png(menu)and
post-terminal.png(background)atNEWroot/reference-118/capture-dark|capture-light.
UsehelperPHYSICALOwnedUnionBounds;NativeRectmetadataDPIvirtualizedLOGICAL.
BothDesktophashes/startupregistryUNCHANGED. No furthermanualstepneededcurrently.
4. DayanalysisCOMPLETE/FROZEN: shadow-audit/reference118-measured/
measurement-and-proposal.md,actual118-paired-profiles-and-fit.json,
current5f6-vs-actual118-paired-code.json,4xstrips/profileplot. RawCPUalpha49vs
restoredscreenshotalpha64 DIFFERENTBASIS! Actualpairedcurrentvs118top/bottom
RMS.29-.43A8 <quantbound2.44-4.81. DONOTretuneexternalcurvefromwrongbasis.
BothcurrentsidesN0valid(backgrounddark),4directionparityNOTproven. Empirical
single/dualGaussianfitparamsNOTproductionrawconstants. KeepClearfixonly.
5. Ddriver65D5AA34... fixesnullsafeDay.PhasesandQPCassignment;rawPost500msgzip
savedBEFOREparser.12oldseqT1+4..9WGClaterframesderivedPASS,globalrunfalsekept.
live-remainingactuallyCAPTUREDlightchild20PNGbeforeparsererror;recovered6postT1
framesatlive-remaining-derived-light-child.json. Onlymissinglightgrandchild+
Settings/closed15sidle for5F6, butdonotrunifABI/queuechangesfinalcandidate.
Prefix30derivedprooflive-candidate-derived-prefix30.json:33gates/0FGevents/
0forbiddenbeforecaptures. ActivePrivate15.875->30.566->37.617->38.840 NOTidle.
6. Reporttopdraft5127/5F6evidencepending. NeedFINALpostABI/queueRelease/fulltests/
AOT,baseline+freezevalidation,actualcontent+14motion+30reuse/resourcesclosed15s
<=30MiB+Settings45sunload+exactprobe/newSHA/docs. STOPBEFORE4.4; noDesktop/
workingprofiles/Gitpublish/CUA/input/foregroundactions. Nootherpollerintended.

2026-12-08 NEW ACTIVE REQUEST supersedes the completed bar pass below:
Read attachment73667c86-cb44-4707-8bae-c19b1edce18a/Pasted text.txt.
Only TWO fixes: unify Day/root/child shadow to the accepted CONTEXT MENU1.18.0
profile, and fix flashes/truncated transitions against animation behavior4.2.
The preceding4-defect request92c0a5d0 was REPLACED: border/grain are now FROZEN,
as are CPU text/fractional bars/Settings/What'sNew/Iconify/providers/memorypolicy.
User requires threeHWND DeferWindowPos batch, pre-showalpha0, synchronizedalpha,
guaranteed terminalt1 entry/exit,backdropreuse; honestremainingplatformframegaps.
Reference15B7candidate remains baseline5104tests. New evidence root
D:/Ai/Codex/2026-12-08/halobattery-shadow-transition-fix contains request.txt and
33file compact surfaces-before.json.gz. No new build/app/check completed yet.
Agentmenu owns shared surface/layers/interop/clock animationONLY (notborder/grain);
agentday owns shadowbitmap/profile/tests plus read-only1.18source/profileaudit;
agentbuild owns D-only capture/QA drivers, no app launches. Root central build,
fulltest/AOT/strictlive/probe/docs after freeze. Max3agents, allexisting.
NEXT: collect source-backed proposals, implement/test shadow+animation, validate
frozenborder/grain/text/Settings snapshots, then exactnewcandidateverification.
No CUA/inputcapture/activation, Desktop/installed/userprofile/Gitstatechanges,
push/tags/installer/release. STOPBEFORE4.4. Do not redo completed15B7checks.

LATESTNEWPASSCHECKPOINT: allsourceFROZEN,Releaseclean0/0(32.65s),full5127/0/0
(1m47s),NativeAOT0/0. CandidateNEWroot/publish-candidate/HaloBattery.exe SHA256
5F6FE0FA42982E006BB47516EAC48581828F301201951CDC993BA27C7ABE76E7.
Initialfulltest5121pass6fail were NEWtestnamedTransparentwhitevsactualpremul0;
ONLYtestexpectationfixedcanonicalRGBA0,allassertionsmaintained. CleanfullTRX
NEWroot/tests/shadow-transition-clean-full.trx authoritative. AOTnotrebuiltfor
test-onlychange. Sessions20491/50495/56989collected. Originalvalidatoroutput
OLDroot/validation-shadow-transition Verifiedtrue1661/222/22/842/goldenboth/
baseline4885multiplicities,PECLR0/oneEXE/stockHID. Frozenraster24checksPASS.
NOWRUNNING session46253: NEWroot/verify-shadow-motion.ps1 -PublishNEWroot/
publish-candidate -RunNEWroot/live-candidate -ExpectedExeSHA2565F6F... -VerifySettingsUnload.
CollectitFIRST; doNOTstartanotherapp/poller/capture/buildwhileitactive.
Itusesexternalnewhelper96boundedframes,1Mpx,24MiBpersequence/200MiBtotal,
14sequences2themes(start/end/switch/cross/children),30reuse/resourcecounters,
strictpassiveforegroundWinEvent/noinput,noCUA,noactivation,one45sSettingsunload.
HelperlatestSHA FE867EBD79D2D381B6FD8D5A50AFA4E5BF2E50357A823960CA1222164A51D509.
FirstsubmittedframeisnowALPHA0;doNOTlabelitslatencyvisibleopeningorcountasFPS.
Usefirstnonzerocadencesample/WGCforactualvisiblelatency; currentrawtimingseparate.
AfterdriverExit: rootmustrunNEWroot/verify-final-probe.ps1 exactcandidate/noother
poller; inspectactualcapturedframes/terminal0/groups/4xshadow, nofalsePASS.
Rootdocsreport/status/changelog NOTyetupdatedfornewcandidate; old15B7reportstill
historical. Neednewresults+honest1.18profilegap, stopbefore4.4.

Legacyreferenceprep: buildagentcopiedEXACTDesktopruntime toNEWroot/reference-118/
runtime,1475files139567235bytes,fullfileSHAmanifest/copyCinputsrehashedunchanged.
EXE6EFECDC7... sameDesktop. NOlegacylaunchyet! D-onlyrun/stop/capturemetadata
scriptsstillbeingprepared; isolateAPPDATA/LOCALAPPDATA/TEMP/TMP, observerflags
--verify-native-io --test-stop-file Dpath,updates/notificationsoff. Neverdirect
Desktoplaunch(writesexe-adjacentwriteprobe). No nonactivatingoldmenuQA exists;
mayneeduseropenoldmenuonce afterrootstartsDcopywhennewQAclosed. Actual1.18
nativeDWMshadowprofileNOTestablished; CPUexternalcurveunchanged4.2. No claim
exact1.18matchuntilrealcapture/profile. Source-onlyauditdocumentednoauthoredparams.

LATESTLIVEUPDATE: session46253COLLECTEDExit1, appnormalExit0. NEWroot/live-candidate
saved12of14sequences BEFOREexternalforegroundchangeatseq13 =>Controlledfalse,
no productfailure attribution. All12terminalcoveragegatesnull dueDdriverbug:
correctNativeTerminalFactsobjects alreadyexistbutassignmentblocklastTerminal/
terminalSystemMs/afterTerminalwasMISSING. BuildagentNOWfixesDdriver+derives12old
capturesreadonly(originalreceiptunchanged),strictcontrolfalsepreserved. DO NOT
rerun12capturesforanalysisbug. Missinglightchild/grandchild+Settingsunload/resources
stillneedactualnewcandidateverification afteroldreferenceclosed. RootprobeEXACT
5F6FcompletedExit0 atNEWroot/probe-candidate (no otherpoller),no needrepeatunless
productioncodechanges. Fulltests/AOTunchangedvalid.
NOWRUNNING EXACT1.18 Dcopy PID8720 started01:14:41.9958738Z, isolatedprofile
NEWroot/reference-118/run-dark. StartscriptloadedexactSHA6EFECDC7... andDpaths.
USERASYNCQUESTIONPENDING: openany1.18devicecontextmenuonceandreply'открыто'.
No backgroundsemanticoldmenuentrance; useraskednoinput/activation bytools. Do NOT
useCUA/clicks/SetForegroundWindow. Whilewaiting continueD-onlyanalyses, no new
app/probe/poller. Onuserreply readGet-Reference118Windows.ps1 -Run... ownHWND;
Capture-Reference118Menu.ps1 -Run... -WindowHandle<actualvisibleownmenu> -Output
<NEWDchild> [-CloseViaObserverAfterReady] capturesforegroundunchanged+reference
thenbackground. Stop-Reference118.ps1 observernormalquit/no kill,postcheckCinput
hashes/startupregistryread-only. DoNOTrestore/modifyuserconfig/registry. Source
startupflags intendedskipmigrations, compiledvariantlimitrecorded. Do NOTtreat
silenceaselapseasuserreply. Actual1.18profilemeasurementstillpending.

CURRENT UNFINISHED ACTIONS new2-fixpass: dayagent SHADOWCODEFROZEN:
NativeSurfaceShadow.Draw unchangedexternal28/3curve then AA-Clearactualpanel
at(Padding,Padding),not+8shiftedshadoworigin. OwnedClearpaintdisposed.12newtests
plusoldinsidealpha expectationchangedto0(explicitnewcontract); oldexterior4.2
fixtureunchanged. OptionalHALOBATTERY_SHADOW_EVIDENCE_ROOT emits125%profiles/4x.
DoNOTclaimexternalcurvealready1.18: annotatedv1.18tag38fd57a3... peelsCOMMIT
3c2a07260ee0946879dbf4851939506ee20ef72f. halo/flyout.py1.18menuusesnativeDWM,
NOauthorDropShadowparams28/8/102. Actual1.18menuWGC/profileNOTfoundyet.
Menuagentanimationimplementationlanded; pending~5minpureHDWP/terminaltestsand
reentrancyreviewbeforeFREEZE. PrepareRasterfrozenbyteexact. Newdiagnostics
GroupCommit/RecentTerminals+layerrects+QPC/alpha/progress/terminalretainedforQA.
DoNOTcompilewhileagentstillmodifying. RootneedcentralRelease/fulltest/AOTafter.
Buildagentexternalnewcapturehelperbuilt0/0 syntheticchecks, noapplaunch. Itmust
continueaftertargethideandretainentry/exitterminal, bounded96frames~350ms(30
firstframes@240Hztoo short); neverlabelULW/counterasDWMproof. NewDdriverspending.
RootDverify-frozen-surfaces.ps1 ready; compare33baselinehashes+PrepareRaster;
fulloriginalbaselinevalidatorstillrequired1661/222/22/842/goldenall.
Legacycapturepathconstraint: exactDesktop1.18EXE6EFECDC71E7EA1C43AF5B65E2912CC
630C0F110D6E712E01F4FFB608B42CEE37 (6635415bytes). NO--profile-dir, APPDATA
overrideworksifportable.txtabsent. DirectDesktoplaunchFORBIDDEN: startupcan_install
createswriteprobeNEXTTOEXE evenwithDAPPDATA. --verify-native-io --test-stop-file
<Dpath> skipsregistrymigrations. RootapprovedbuildagentPREPAREexactfullruntime
Dcopy+allfilehashmanifest/isolatedAPPDATA+LOCALAPPDATA+TEMP+TMP/configupdatesoff,
observerstopflags; NOlaunchbyagent. No nonactivatingprogrammaticoldmenuentrance
exists. MayneedoneUSERmanualmenuopenafterrootstartsDreference, thenbackgroundWGC;
doallcandidateworkfirst/askonlymissingphysicalUIstep, notpermissionagain. No CUA.
No newcandidatebuild/test/live/probe yet, allsourceeditsstillunverified.

2026-12-08 LATEST COMPLETED RESULTS (supersedes pending commands below):
- Candidate15B7F5619A85D60D2109EAD35DE1B7B528A7168BB619C53DCBD4628CDE3D6BC1,
  publish-unframed-fractional,47305216bytes. CleanRelease0/0 (51.95s),fullsuite
  5104/0/0(2m31),NativeAOT0/0,validatorVerifiedtrue1661/222/22/842/goldenall.
  All command sessions51581/91290/42683 collected. No rebuild needed for docs.
- live-unframed-fractional complete18captures+3levels/rename/theme/2childidle
  unloads/coordinatedExit0,noForbiddenModules. ReceiptFAILED8gates: coldDay34.026
  and7reusecomparisons. Derived foreground audit finds7externalHWNDtransitions,
  including foreignsamePID68506->466238 betweenwarm2/3; fullrunNOTstrictcontrol,
  don'tblameproductreuse or user. Originalreceiptpreserved. ParentobservedPrivate
  16.684baseline,17.113closed15s,18.133/19.816afterunloads;GDI287/USER116plateau.
  WarmDay7.246/menu13.664medians withcontrolcaveat,coldgoalremainsopen.
- reuse-unframed-fractional-controlled short SAMEEXE run PASS30switches,
  sameDayHWND/samerootmenuHWND,0foregroundWinEvents,0nativeinput,0forbidden,Exit0.
  Passiveforegroundobserveronly,noinputhooks/capture/activation/suppression.
  Completedchild/capture/fullsuiteNOTreplayed. Session44976collectedExit0.
- probe-unframed-fractional PASSEDsameexactEXE,Exit0/validJSON/PECLR0/stockHID/
  0forbidden,1.865s. RealBeast79%,Flow26%,Xboxcontroller100%,S24lastreported83%
  offline; WGI3537:105d+XInputslot0 logged. Nootherpoller,allHALOoverridescleared.
- docs/migration/phase4-stage3c-single-exe-skia-tray-ui.md rewrittenwithcomplete
  architecture/audit/builds/realprobe/resource/capturelinks/knownlimits. STATUS
  andCHANGELOGcurrent. 37rowledger+12actualbarPNGs linked. Finalpaired8surface
  audit COMPLETE atfinal-paired-visual-audit/metrics.json anddark/light1xcontact
  sheets,5.492Mdiagnosticpixels. Bodyenvelopes matchDay/root/low; childhas2explicit
  extraactions. Header/Today/infoUIAboxesmatchfloatprecision; materialstilldiffers.
- All ownapps exited0; noactivebuild/live/probe operation. NoDesktop/userprofile/
  Windhawk/installer/remote edits. SourceFROZEN. FullparityNOTaccepted: SWCA
  material/tint/noiseresidual,tooltipAcrylicfallback,softmask/FP16/UIA andcold<25
  remain. Do nothide these behindpassedtests. Stopbefore4.4.
Latestbarspacing/heightfixisimplemented,testedandcaptured; nohistorydatasmoothing.
RootinspectedfreshdarkDay/lightmenuanddark1xcomparisons; scopedfinaldiffcheckclean.
FinalCIMreadconfirmed0HaloBatteryprocesses; all3agentscompleted/frozen.
No required runningoperation or unfinishedverification for this bar correction.
BroaderStage4.3cremainsOPEN forlistedmaterial/tooltip/coldlatencyconstraints;
nevermarkfullparityaccepted. Ifcontinuingthatbroaderwork, resumeatthoseknown
residualswithaconcreteconstraint-compatibleproposal, notoldfailedregion/radius/
grain-opacityguesses. DoNOTreruncompletedbuild/test/live/probe/captures merely
becausecontextcompacted. Stopbefore4.4.

2026-12-08 CURRENT CONTINUATION: production frozen. New candidate
`publish-unframed-fractional/HaloBattery.exe` SHA256
`15B7F5619A85D60D2109EAD35DE1B7B528A7168BB619C53DCBD4628CDE3D6BC1`
published clean NativeAOT (session91290 Exit0). Full suite5104/0/0 (session42683)
passed, but Release had one CS0618 in optional test-PNG output. Day agent fixed
ONLY obsolete DrawImage overload; central clean Release/full suite session51581
is currently running (build-unframed-fractional-clean.log and
test-unframed-fractional-clean-full.log). Do not rebuild AOT for test-only edit.
Six fractional-bar tests preserve exact6.125DIP pitch/4.525width/1.6gap and
0.75DIP per real percentage; optional test evidence emits12PNG1x/4x+6JSON.
Do not straighten real bins/demo integer seed. Latest user noticed both gaps
and non-smooth tops; raw bar Bounds now reach existing4xAA without independent
left/top/width/height rounding. Source/demo data unchanged.

Controlled current opaque material run COMPLETE: material-transfer-current-opaque,
four cells, Exit0, realinteraction0, no foreground change,0forbiddenmodules.
Paired existing source/current analysis: opaque-source-current-analysis/comparison.json.
Gray0->192 summary response source/current dark11.452/7.163RGB; light17.643/17.238.
Tone differences remain~1.5-2.8RGB in clean patch; not exact material parity.
Grain mechanism audit full-visual-parity-audit/grain-mechanism-readonly.json proves
own SDK six-level noise has correct amplitude; separate residual0.76-0.86RGB RMS
exists with SWCA. Do NOT lower accepted.02/.005 to hide it. Private SWCA noise
not proven and no exposed independent noise/luminosity control established.
Do not claim full Stage4.2 visual parity/acceptance. Native backdrop rounding and
actual Acrylic now visible in composited captures; binary region oldfix was not.
Latest source comment-only cleanup clarifies unframed default/no38; no behavior
edits after candidate. Existing inline-edit drag outsidepanel lacks capture;
recorded deferred limitation, not changed in this visual pass.

NEXT: collect51581, run validate-candidate.ps1 on exact new EXE/full clean TRX,
then verify-live.ps1 with both composited switches in NEW directory. It now has
strict GPU/module regex incl WARP/d3d12/dxgi/dxcore; never weaken acceptance.
No concurrent build/test during latency measurements. Then exact headless
verify-final-probe.ps1 (prepared D-only, requires ExpectedExeSHA256) with no other
poller. Update full stage report/status with final results and honest residuals;
close own apps normally, stop before4.4. No currently intended running app.
All three agents now frozen; only D visual-ledger report pending from day agent.

2026-12-08 latest maintainer steering: full visual parity is explicitly NOT
accepted. Audit/fix ALL Day/menu rendering differences against exact accepted
4.2 EXE01A4C2C1, both themes,125%DPI,3menu levels. Do not restrict scope to text.
Keep singleEXE/CPUparent/noForbiddenModules/idle<=30MiB/<25ms and stopbefore4.4.
Fresh baseline: window-only WGC reference-01a4-full-audit failed139F at session
creation despite valid HWND; preserved, exactreferenceExit0. MonitorROI fallback
reference-01a4-monitor-audit PASSED8dark/lightDay+3levels captures, foreground
unchanged, exact01A4loaded+Exit0. Includes actualdesktopcomposition, allmetadata.
Current agents: day owns shared Full/Tight text metrics, DirectWrite and Day
geometry; menu owns native base/menu/shadow/hint/glyph/rename matching; build owns
D-only reference/cadence capture tools. Do not overlap their source edits.
Recent4994/0/0 and AOTpublish-dwrite-alpha/live-dwrite-alpha completed. That live
cleanly passed30switches,rename,2idlechildcycles+allExit0, parent20.344MiBprivate,
GDI286/USER116plateau, noforbiddenmodules; warmDay6.795/menu11.027ms medians.
ColdDay60.767ms remainsfailure. Auto+startupwarmup attempted next compile FAILED
CS1686 atNativeDirectWriteTextRasterizer127 (address-taken transform capturedby
FindIndex lambda). Dayagent fixing withnewfullaudit; no newAutoEXEpublished.
NativeSurfaceStartupWarmup helper+3tests/rootcall integrated but not tested.
It renders4tinyCPUtextruns thenreleasesallresources, exposesstartupcost; noHWND.
ExistingwindowWGC cannot showULWglobalalpha/position. ExternalmonitorROI helper
nowbuilt0/0/cropselfcheckPASS atcapture-helper/bin-monitor, driver opt-in
-CompositedEntrySequences. Oldwindowhelperunchanged; noactualmonitorcapturerun yet.
Material/shadow audit found genuine architectural differences: nativeSWCA plus
BGRAoverlay is not DesktopAcrylicController's separateTint/Luminosity graph;
currentnativeDWMshadow is not sourceCPU-equivalentmanualBlur28/offset8/80pad.
Menuagent approvedgenericgeometry/glyph/selection/rename/hint/motion/1xshadowfixes;
no guessedmaterialalphas or behind-desktopCPUcapture workaround permitted.
Report is draft docs/migration/phase4-stage3c-single-exe-skia-tray-ui.md. Update it
with final measurements, not merely self-reference pixel tests. No accepted
visual-parity claim, no publication. Resume exactpendingbaselinecapture first.

Latest unfinished action 2026-12-08: collect CENTRAL sessions88157 (Release/full
suite, build-full-parity-shadow.log/test-full-parity-shadow-full.log) and90967
(AOTpublish-full-parity-shadow.log/output publish-full-parity-shadow). Sources
currently FROZEN. CS1686 fixed. Prior target59tests57pass/2fail revealed valid
DWriteOUTLINE6 on legacy4xlargeem, nowexplicitlyhandledasboundedNaturalSymmetric5
mask fallback withactualrecommendationretained+regression, noassertionweakening.
Day nowusesrealWinUIFull/Tight/fontcapheight/ceilheightbaseline/layout-roundrules,
directphysicalLucidepaths,source3.9dash/gridbothsamecontour,sourcewrapping/info.
MenuABCE fixedsourceFluentglyphs/widths,selection,renamegeometry/painter,hint120ms,
4edgemotion,systemanimationpreference,stationaryworkclip,missingnoiseNONE.
ShadowD usesseparate1xlayeredtransparentHWND (80pad) so4xcontentnotpadded; shared
pacer/alpha/motion butsequentialULWsubmissionsnotclaimedatomicDWMbatch. Source
Blur28=>Gaussian sigma28/3;315exterioralpha samples onacceptedframeSHAfitmax1A8,
sourceoffset8/alphas4D66. Allresourcesretireonhide, nohiddenpool. MaterialF still
unresolved; SWCA+BGRAfill currentlyunchanged, nofalseequivalenceclaim. Verifyafter
newbuildexactmonitorROIcaptures+resourceallHWNDcounts/presentationcadence; build
agentupdatingDdriverforbothcleanwindowPNGsANDcompositedshadow/materialPNGs.
Do not reruncompleted4994baselineoroldcapturedframes exceptforchangedcandidate.
Thenvalidatefinalassets/freeze/TRX,realheadlessprobe,updateaudit/report/status.

Latest continuation point (after above): BEE3B7C91EE6F9F2369C061CA6EB31A20C8D28AC53DE9FD0007AD5BFE8BC510A
publish-full-parity-shadow builtRelease/AOT0/0, fullsuite5038/0/0, validatortrue
1661protected/222assets/22locales/842matrix/goldenall. Live-full-parity-shadow
complete: allfunctional/cadence/captures/2childidlecycles+Exit0 pass; onlycoldDay
35.4057ms fails. WarmmediansDay6.544/menu12.622ms. After2unloadsparent19.25MiB,
GDI287/USER117unchangedbetweenclosed5s/15s/unloads, handles345. Forbiddenmodules0.
18PNGs includecleanwindowandcompositedmonitorROI, exactsourceWGCpairedA/Baudit
showsremainingMediumheader-1px/Today-2px,axisphases,menurowpitch+fractionalX,
darkAAtransfer,material/roundedcornerbleed. Userexplicitlyconfirmedmaterial
extendsoutsidecontour; mustfixnativepaintregionnotretuneSkiaCornerRadius.

Current SOURCE newer thanBEE3: menu96DPIunattachedmeasurement+rawCanvasX landed;
main/hintwindowregion derivedfromownedCPUAAalpha>0 bands intersectstationarywork;
binarymaskdiagnostics explicitSoftParity=false,HRGNownershiptests. Preregister
NoShadowbody/ShadowclasseswithoutHWND API+phasebreakdownlanded. RootWarmupRun now
usesitanddecodes/draws/disposesexistingSDKnoisetilein96x64CPU scratch, zero pools.
DayalphaCPUportfromMicrosoftTerminalMITdwrite_helpers shader+queriedgamma1.8/
grayscalecontrast1 added(no fitted .64), LUT<=4096bytes; sourceRootScale1axis
centering+rawmarkerX fixes. TargetedNative772/0/0 build-alpha-corner-targeted.log
passed AFTERthesechangesandrootwarmup. No newAOTyet; no ownappcurrentlyrunning.

Read-onlyUIAfromexact01A launched; firsthelperfailedWPS5[uint],rootcorrectedto
[uint32]. reference-01a4-uia-layout-fixed got VALIDdarkDayUIA22elements BEFORE
submenuQAfailedthis-device,wholeappExit0. DoNOTrepeatreadcompletedDaydata:
Headerlocal58,25,100,22; Today25,111,400,23; Remaining25,64,265,11;
Status25,87,265,10; Number307,65,48,32; Percent358,80,19,16;Info396,18,35,35.
Dayagent now implementing sourceCOMPOSITE mediumnominalSegoeUImetricswhile
keepingactualGoogle500glyphs/advances. All4independentUIAbounds+inkbaseline
matchthisnominalfallbackformula; noper-stringoffset. Waitdayagentfreeze then
newfullRelease/test/AOT+exactlive+refcomparison+probe. Menuagentcurrentlyfrozen.
MaterialFstillUNRESOLVED: DesktopAcrylicseparateTint/Lum effectnotestablishedwith
SWCA; activein-appAcrylictooltipalsoapprox. Do notclaimfullvisualparityuntil
newcomparisonsproveit; documenthonestarchitecturalconstraintsinsteadoffittedtint.

NEWEST 2026-12-08: publish-alpha-region-metrics34612CDD4581B6E2F227737625EA5C77C3360364EEBB6C5DECEC285703099A8F
Release0/0 (37s),fullsuite5079/0/0(1m45s),cleanAOT0/0,validatortrue1661/222/22/842/
golden28659bothorders. ContainsCPUalphaMITTerminalport,rootPNG+classwarmup,
nominalmediumSegoe metrics/sourceUIAproof,rawaxis/marker,96DPIcachedmenu+rawX,
binaryregions. Live-alpha-region-metrics COMPLETED appExit0,18images+childcycles;
but28gatesfailed dueactualnativeinteractiveUI duringcontrol latecycles +cold
goal mustreadreceipt. DoNOTtreatlastUSER119/GDI290asquietidleleak. Earlierclean
sourceBEE3plateauGDI287USER117 remainsvalidonlyforBEE3.
USERlatest: 'гдеакрилипочемуопятьуглынепрозрачные?' Rootviewedexactcomposited
Day/lightLow: material STILLsquareopaqueoutsideAAcontour! RegionMaskAppliedtrue
didNOTclipSWCA. Rootacknowledgedearlyclaimwaswrong. DoNOTrepeatregionradius
tuningorclaimfixed. DenseCPUfill+SWCAoverlaystillflattensmaterial.
MenuagentNOWimplements necessarybackendcorrection: separateNON-perpixelSWCA/
nativeDWMroundedbackdropHWND +constantglobalalphafade; CPUULWcontentHWND NO SWCA
NOdensebackgroundfill, keepsAA/text/noise/border. Sharedpacer/position/cleanup
withshadow,interleaved9HWND3levels; tryDWMroundwithproperNC1px/noextraNativeShadow
andexplicitoutcomediagnostics. NativeDWMcodeonly,parentforbiddenmodules0still
required. Noapps/buildsbyagent;rootcentraltestafterfreeze. Notprovenworkyet.
Dayagentidle/frozen;currentMediumSegoecompositefixalready5079tested. Root
startupWarmupnowpreregclasses(noHWND) anddecodes/draws/disposesexistingPNGnoise;
latestcoldphasesWindowCreate2.76/NoiseDecode.16+Raster2.34ms.Content1.93/Shadow2.31,
sooptimizationeffectivebutreadwholecoldresultbeforeclaim<25.
BuildagentD-onlyPatternHostcompiledW4WX0/0/offscreenGDIselftest11families(3->3),
preparingroot-runmaterialexperiment: boundedknowncolorunderlayONLYbehindown
surface/shadowbarriers,noinput/focus,ownDIB<=2Mpx,20sautoclose; source01A/current
Day4neutralcolors×2themes=>16ROIPNGcombined(default),allcolors32opt. No visible
PatternHostlaunchyet. Thisiscontrolledrecipecalibration, notshippingdesktop
captureworkaround. Preserveoldstatichelper;newmonitorretention1variantinDonly.
Immediateunfinishedstep: awaitmenuagentbackendfreezeandDexperimentdriver;
build/test/AOTnewoutputthenlivepairedcaptures+patterncalibration+exactprobe.
Stopbefore4.4;noneofthesependingvisualfixesaccepted. Allownappshaveexited0.

PRECISE CURRENT NEXT STEP after latest root tests:
1. Source newDEFAULT unframed SW_POPUP(noCAPTION/THICKFRAME), CanonicalSWCA
   no attribute38 read/write; it is FROZEN but not fully rebuilt after default
   switch/test-onlybar correction. Latest BUILT publish-native-backdrop-no38
   SHA F1FB57BC3A430FD7911F5BE4BEA2501D740F6D0F6770DA4EE712BEB89D1BCF6A.
   AOT0/0. TargetedNative798tests797pass/1newbarareaassertfail; dayagentFIXEDONLY
   invalidtestassumption withresolution-derivedcumulativebound, preservingstrict
   everyfractionalstatechangesarea+exacttopsteps. Needsnewtest/fullbuild.
2. LatestUSERnoticedunevenbargaps+heightsteps. NativeDayRenderer nowdrawsoriginal
   fractionalBar.BoundsAA4x WITHOUTindependentrounding; nohistory/binvalues
   changed/interpolated.6newtests100/125/150. Sourceacceptedalsoquantizespixels;
   thisisexplicitlatestqualityrequestoverridesliteraloldsnapping, documentedin
   day-full-parity-audit/fractional-bars/fractional-bars.md.
3. NewBackdrop live-original publish-native-backdrop(full5096pass) lookedcorrect
   butloadedD3D11. Rootisolatedno38freshframed/unframed: UNFRAMEDPASS0forbidden
   (backdrop-no38-unframed-proof,frame-0045PNG,private27.629active,normalExit0).
   Framedprocessstilld3d11/WARP, evenno38; WGCinterruptedbecausewindowclosed
   duringcapture, butfailure-samplepreservesmodules. Read-onlyWindhawk source
   win32-ui-modernizer1.0.5 lines3298/60251 startsD2Dwarmup onCAPTION|THICKFRAME;
   loadedmoduleversionmatches. Strongcausalconsistentnotstacktrace; noWindhawk
   file/settingsmodified. ThusdefaultNoFramechosen, noGPUgateexception.
   SystemTransientUNFRAMEDalsoPASS0forbidden(backdrop-system-unframed-proof),
   butflatRGB83darklookwrong; defaultremainsCanonicalSWCA. Notattribute38proven
   loadercause—doNOTrepeatoldhypothesisasfact. DiagnosticpatchNEVERapplied.
4. Materialreference: layeredPatternHost8cells completed all, butbodymeansinvariant
   despitevisiblecolorfringe. Opaque-only-under-body inset12DIP helper then4cells
   completed: material-transfer-reference-opaque. All7470blankpatchpixelschanged
   pertheme gray0->192 (dark8..11RGB/light13..18). SourceactualAcrylicresponds;
   originalconstantresponsewasnotproofopaque/fallback. Noinput/foregroundwrites,
   ownhelperWinEventlifecycle+3sautoclose, sources/profilesunchanged.
5. Buildagent NOW extends D-onlymeasure-opaque-material-transfer.ps1 with
   -NativeBackdropMode(swca/transient), alwaysnativeFrameHint=false/customShadow
   false forCURRENTbranch, externalmodulelists+strictgatepercell. RootmustRUN
   currentF1FBno38SWCAonceprepared (NEWDdir) tocompare4controlledsourcecells.
   SourceReference4cellneednotrepeat. Derivegeneralthemerecipeonlyfromactual
   transfer/heldoutcolors, noeyeball/per-devicefit. No shippingdesktopcapture.
6. Grainread-onlyaudit: settledsourceANDnativeare.02; early.005Pending->.02SDR
   sharedpolicywithin2..14ms. Source/nativeRMS1.028/1.026, no4xmismatch. BothPNG
   helpersBGRA8, cannotproveFP16internals. Reportgrain-audit/grain-audit.md.
7. Agentmenu frozenDEFAULTNoFrame+No38code; dayfrozenbar/testfix; buildagentonlyD
   driver. No activeHaloBattery or command session currently required. Fullstage
   report/status remainINPROGRESSdraft. NeednewfullRelease/test/AOT, actualcurrent
   materialpairedcaptures/cornerchecks/resource30series+2UIcycles/exactprobe,
   finalSHA+docs. STOPBEFORE4.4. No desktop/installed/profile/remote edits.

New explicit maintainer task supersedes the 4.3b two-executable packaging below.
Implement one thin NativeAOT HaloBattery.exe, with the native Host as a library
and explicit --settings WinUI initialization only in a self-launched child.
Parent owns custom Skia/HarfBuzz day/menu HWNDs and never initializes WinUI.
Preserve accepted Settings/What's New/Iconify, providers, renderer, assets,
memory policy and version. STOP before 4.4, installer, release, push or Desktop.

Evidence root: D:/Ai/Codex/2026-12-07/halobattery-stage43c-single-exe-skia.
repository-before.json pins the 2244-file starting state. New App project,
native surface/menu/day and CreateProcess/job ownership are implemented.
Release and NativeAOT have passed 0/0; latest completed full suite4983/0/0 with all
4885 original names preserved and golden28659 both orders. Initial live AV
0xC0000005 was reversed uxtheme96/98; fixed and regression-pinned. Subsequent
NativeAOT ordinal suffix resolution NRE required ExactSpelling=true. Corrected
HarfBuzz table ownership uses native Duplicate over fixed bytes, not FromStream.
Only own QA failure responses gained full stack details, no debugger/memory reads.
Live-hover-safe passed native30series, 3levels, rename, dark/lightWGC and Exit0;
its child exposed a XAML metadata-provider regression. Fixed by forwarding the
official XamlControlsXamlMetaDataProvider in App, not changing frozen App resources.
That child fix compiled/AOT-published but still needs a successful live startup.
Latest built output is publish-physical-paced-fixed; sources are now newer.
The subsequent live-physical-paced run was contaminated by actual tray clicks:
its closed15s38MiB/USER135 is NOT an idle/leak measurement. Clean prior run
settled17.355MiB private,2.121MiB WS,GDI286/USER116; no forbidden modules.
User explicitly saw uneven text and low FPS in OUR test candidate. Do not blame
another user build. Shared CPU DirectWrite grayscale coverage for Day/menu is
implemented with source SHA/table/axis/glyph guards, preserving font assets.
Release build-dwrite-fixed.log0/0. Targeted33 cases:31pass/2fail, exact tooltip
RGB parity differs1 due an extra premultiplication stage. Day agent is fixing
this by retaining Alpha8 coverage until final layer composition, no tolerances.
Animation preparation previously consumed~60ms of the250ms entry: first frame
alreadyalpha156. NativeSurfaceTimeline now prepares before mapping and submits
t0alpha1, then starts fullcurve. Native high-resolution waitable clock tracks
actual monitor Hz; ULW submission cadence is not DWM presentation FPS.
Next: compile/test corrected Alpha8 path, fullsuite, cleanAOT newoutput, validate
finalassets/freeze, run quiet live30series+earlyWGCcadence+childidlecycles and
realheadlessprobe. Cold<25ms remains NOT met in completed measurements.
User deferred smoke tests for5minutes at2026-12-07 18:58:29UTC; hold expired at
19:03:29UTC. No test windows were launched during that interval. Builds/static
work continued. No own HaloBattery process remains from the failed live runs.
Current agents: day fixes Alpha8 composition; build updates only D: QA driver
for actual-input contamination and early external WGC recorder; menu audits
source typography read-only. No own HaloBattery process is intentionally running.
Do not claim acrylic visual parity, <=30MiB or <25ms until actually measured.
Earlier Avalonia spike loaded d3d11.dll and fell back to Transparent; only its
single-EXE/bootstrap/launcher mechanics are reused, never Avalonia itself.

## Completed Stage 4.3b - two-process NativeAOT split (2026-12-07)

The maintainer accepted Stage 4.3 and explicitly superseded the historical
single-process rule below. Implemented: permanent native HaloBattery.exe
owns providers/config/history/updater/tray; lazy HaloBattery.UI.exe owns all
WinUI surfaces, connected through an authenticated current-user named pipe.
UI retires after 45 seconds with no visible surfaces or pending durable writes.
Core/Tray/native host must exclude AppSDK, WinUI and WinRT.Runtime; the tray
must not load d3d11/dcomp. Visuals, providers, renderer, memory policy and 2.0.0
are frozen. STOP before 4.4/installer/release/push/Desktop replacement.

Final evidence:
`D:/Ai/Codex/2026-12-07/halobattery-two-process-split`.
`repository-before.json` and `freeze-before.json` pin the accepted source state.
Integration: native Host project, serialized state dispatcher, SID-only pipe,
remote cached UI facade, durable-write fences, 45 second idle policy, native
Preferences fallback and TrayPID QA proxy are implemented. Exact reply flush
barriers coordinate Quit/Shutdown; the channel remains alive through UI drain.
Release and both NativeAOT EXEs passed 0 errors / 0 warnings, both CLR directories
0. Pinned neutral net10.0 Skia/HarfBuzz wrappers remove their implicit WinRT refs;
native DLLs/package versions/render algorithms are unchanged. Source-generated
wire metadata and scalar parameter parity are covered. Symbols stay in build.
Final full suite: 4885/0/0, exact 4787 original case multiplicities preserved;
golden 28659/28659 forward/reverse, 0 pending. Final logs are build-final.log,
test-final.log and publish-verified.log. Do not rerun their superseded failures.

Exact Tray SHA: 2F31AAC1DB7C492DBCC2B782757911EE66384276B780293F77C699650C1315AE.
Exact UI SHA: 26852C3F92CDC0305328C4D4DD909B3332551F6EEEF0DD1CFAD4BAA289474823.
Complete side-by-side payload: evidence-root/publish-final. Stock HIDAPI remains
73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2.
Exact final probe-complete passed Exit 0/valid JSON/no forbidden modules.
Exact final live-complete-confirmed passed all surfaces, setting mutation/restore,
warm reuse, two idle unloads, additional cold start and both Exit 0. No foreground
activation/Computer Use/input injection/Strings/forced collection was requested.
Native post-unload: 17.992 MiB Private/21.352 MiB WS, handles 331->330 over two
unloads, unchanged GDI286/USER114. UI actually used about204 MiB private before
exit (not the estimated130-150). 1235 protected hashes and842-row matrix unchanged.
All own test processes are closed. User closed Desktop for probe; no Desktop
files or user profiles were replaced. No active verification operation remains.
Report: docs/migration/phase4-stage3b-two-process-split.md.
Next unfinished step is the separately authorized Stage 4.4; do not start it
without the maintainer's next instruction. Do not replay completed cleanup or QA.

## Completed Stage 4.3 - Python retirement (2026-12-07)

The maintainer accepted and closed all of Stage 4.2, including the exact 01A4C2C1
NativeAOT and its resource control. The historical stop/acceptance gates below are
superseded by this explicit authorization for Stage 4.3 ONLY. Stop before 4.4,
installer work, publication or release. Runtime/visuals, providers, native/hidapi,
memory policy and version 2.0.0 remain frozen.

Inventory and reversible pre-removal archive:
`D:/Ai/Codex/2026-12-07/halobattery-phase4-stage3-python-removal`.
`legacy-before.zip` SHA256:
`D48A89C2F155E3C54A7FA1AC5D7DF5E0D35465BC2EE2CE2555CD086C6A96F063`.
Asset transfer, autonomous test fixtures and exact journaled Python removal are
complete. Removed 530 source/infrastructure files plus 13 derived caches. The
167-file old freeze (including a font generator) and separate entry point are
fully accounted for. Moved 580 non-Python halo assets and deduplicated one;
canonical .NET sources are assets/iconify and assets/halo.ico. Active fonts and
all 232 published assets / 22 embedded locales remain byte-identical to 4.2.

Release 0/0; clean NativeAOT 0/0, CLR directory 0; full serialized suite4787/0/0
with the exact original case-name multiset and28659/28659 golden both orders,
0pending. All699 frozen production/native entries and24definitions remain exact.
Core/Tray Release/AOT graphs exclude AppSDK/WinUI. No HIDAPI override, CLR payload,
new package version, runtime or visual edit. The PowerShell7.2+ publisher validates
existing pinned tools and complete package archives without Python or installation.
Two build-only archive manifests gained missing raw pins for already accepted
packages; dependency locks/versions are unchanged. Independent package signature
checks had offline revocation-availability warnings, retained in the report.

Exact EXE SHA256:0CCC684B935A888548DEB323C814DF730E2E9B76A6313D953C422D6ED5810E18.
`D:/Ai/Codex/2026-12-07/halobattery-phase4-stage3-python-removal/publish-final/HaloBattery.exe`.
Headless probe Exit0/validJSON/noXAMLorCLR; actual5records documented in report.
Isolated GUI Settings/What'sNew/licenses/reopen passed and exited0. No own test
copy remains running. Desktop/installed copies and working profiles untouched.
Report:[phase4-stage3-python-removal.md](docs/migration/phase4-stage3-python-removal.md).

STOP BEFORE4.4. Precise next action is await maintainer instruction; do not repeat
completed builds/tests/probes solely for continuation. Installer/release/signing
workflows are inventoried but not migrated. Five native/installer/release/badge
Python helpers remain intentionally; none is a .NET build/test/publish dependency.

## Accepted Stage 4.2 - original submenu fade and reference Settings (2026-12-07)

Maintainer correction: keep the improved device-card/root-menu transitions,
but restore SUBMENU animation to the accepted resize-stage 7FB1434 policy.
CustomTrayMenuWindow again sets FadeOnly=parent is not null. Root/card motion
remains 250ms/167ms/36DIP; child/grandchild use 250ms/167ms opacity only (0 DIP).
Sibling replacement and children dismissed by root-device replacement hide
immediately, as in 7FB. Current retirement/error cleanup, generations and root
reuse remain; no whole-application rollback or separate Settings process.

Settings/MainWindow/startup/controls: 80 compiled inputs are byte-identical to
7FB. They already matched that reference before this correction; no new Settings
visual or speculative alpha39/style workaround was introduced. The maintainer's
reported manual resize regression is NOT declared fixed solely from source SHA.
A fresh exact NativeAOT repeat exercised 200 native left/top resize steps:
253 WGC events, 60 retained pixel-checked frames, 0 black edge bands. Permanent
Mica, cancel/hide-during-resize, saved final bounds and reopen/drain passed.
Physical mouse sizing-loop acceptance remains pending; prior up-to-49px content
lag and unresolved generic Composition retention are still limitations.

Exact NativeAOT submenu check supplies logical hover through the existing QA
seam without moving the real pointer. Root/child/grandchild stay open: offsets
36/0/0 DIP, timing 250/167ms, normal Exit 0. The earlier compound batch assumed an
outside cursor while waiting 250ms, conflicting with 200ms submenu close grace;
that interrupted check is not credited. Production dismissal rules were not
suppressed to make it pass. No mouse/keyboard capture or foreground activation.

Release: 0 errors / 0 warnings (42.61s), clean NativeAOT 0/0, CLR directory 0,
no IL2xxx/IL3xxx or CoreCLR/clrjit payload, stock HIDAPI/no override.
Full serialized native-accounting suite: 4787 passed / 0 failed / 0 skipped; all prior
cases retained. Golden 28659/28659 in both orders. Core/Tray dependency boundaries,
Gen0MaxBudget=1048576 and ThreadsToKeepAlive=4 remain unchanged.
EXE:`01A4C2C1F7EE541E77BA37DB92A9958F42F69DBB9A997B2F8841CB263605AED3`.
`D:\Ai\Codex\2026-12-07\halobattery-shell-transition-parity\submenu-restore-7fb\publish-final-approved\HaloBattery.exe`.
Evidence:`D:\Ai\Codex\2026-12-07\halobattery-shell-transition-parity\submenu-restore-7fb`.
Only three compiled inputs differ from 02287: CustomTrayMenuWindow, TrayContextMenu
and its existing transition QA. Frozen Settings/Day/renderer/providers/Python and
all 842 matrix rows remain exact. STOP before Stage 4.3; no Desktop replacement,
Git publication or release. Await maintainer acceptance of the ordinary launch.

Ordinary combined Demo was launched and verified with QA endpoints disabled. It later
exited normally (Exit 0, 2026-12-07 10:18:42 Asia/Novosibirsk). The report-time
process inventory found no running HaloBattery process.
Exact loaded path/SHA/PID receipt: `D:\Ai\Codex\2026-12-07\halobattery-shell-transition-parity\manual-restored-01a4\loaded-proof.json`.

## Previous candidate - Stage 4.2 combined resize and shared tray motion (submenu slide superseded) (2026-12-07)

This is one Stage 4.2 result, including the accepted Settings resize work.
Settings keeps system Mica continuously, synchronizes the light/dark native frame
and defers optional chrome/drag-region/state/spotlight work until resize ends.
The accepted 7FB check found zero black edge bands in 120 retained dark/light
left/top WGC frames. Content can still reflect the prior native resize step
(up to 49 px in that fast synthetic run); a universal one-frame bound was not
proved. These completed measurements are reused, not relabeled as a new run.
All Settings/Mica/SettingsResizeUnderlay inputs remain exact in this candidate.

Following maintainer feedback, root menus and submenus now share the card's
whole-surface Composition motion:250 ms entry /167 ms exit,36 DIP edge slide and
original Bezier curves. The earlier literal Python120ms fade /instant-close
interpretation is superseded. Material, contour, shadow, fonts and grain are
unchanged. Live same-locale root reuse no longer hides the native HWND between
devices; latest-request epochs remain. Logical close is immediate, native hide
and resource disposal follow the exit batch and descendant retirement. An
animation-start/completion failure still proceeds through owned cleanup.
Fading old menus cannot steer a newer menu through stale key events.

Release: 0 errors / 0 warnings (45.02 s); clean NativeAOT 0/0, CLR directory 0,
no IL2xxx/IL3xxx or CoreCLR/clrjit payload, no HIDAPI override, stock HIDAPI.
Full serialized suite:4787 passed / 0 failed / 0 skipped; all 4787 previous
cases retained. Golden 28659/28659 in both orders. Core/Tray dependency boundaries,
Gen0MaxBudget=1048576 and ThreadsToKeepAlive=4 remain unchanged.

Exact NativeAOT: 13 complete rapid cycles PASS, including root/Day reuse,
latest-request races, three-level z-order and explicit entry/exit motion checks.
HWND 14 throughout, final successful batch GDI 329 /USER 142; all owners/hooks 0.
Longer attempts interrupted by external foreground/click events are retained
but not credited as pass. Two background WGC runs each switch devices 15 times
on the same menu HWND. Entry run covers 3.06 s/121 frames; close run 121 frames,
WindowClosed after requested animated dismissal, with 11 fading observations.
No pointer/keyboard injection or foreground activation. Normal Exit 0; own copy
closed before the complete test suite. No ordinary app is claimed running.

Generic Composition/kernel retention remains an unresolved pre-existing issue;
accepted 7FB already reproduced +2 Composition handles per destroyed menu window.
This task does not claim a general memory/handle plateau. Maintainer visual
acceptance remains separate from automated evidence.

EXE:`02287E68D4BDA69B9753747B37FA7FF1EDA049EA1DFE0B7C80D3AAF468632960`.
`D:\Ai\Codex\2026-12-07\halobattery-shell-transition-parity\menu-final-guard\publish-final-approved\HaloBattery.exe`.
HIDAPI:`73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`.
Final receipts:`D:\Ai\Codex\2026-12-07\halobattery-shell-transition-parity\menu-final-guard`.
Relative to B554 only five compiled tray-motion/QA inputs changed. Day design,
Settings, What's New, IconRenderer, CardView.CompositionMotion, grain calibration,
OwnerAffinityDispatcher, TrayTrace, 98 providers and Python inputs remain exact.
The 842-row matrix is byte-identical. No Desktop replacement or publication.
STOP before Stage 4.3. Reuse completed verification receipts on continuation.

## Previous candidate - Stage 4.2 tray surface transition parity (superseded menu timing) (2026-12-07)

Accepted input: persistent Settings Mica base 7FB1434 / 4778 tests. Tray transitions
now follow the actual legacy references. Tag v1.18.0 supplies the Python menu:
120 ms linear opacity entry, no slide/scale, immediate dismissal, 200 ms submenu
hover grace and 30 ms outside/focus polling. The tag has no BatteryDayWindow;
the accepted local review-kofi-546 prototype supplies its 250 ms entry / 167 ms exit,
36 DIP edge slide and original Composition Bezier curves.

Live Day HWNDs are reused across device requests. During dismissal only the
latest successor waits for Dismissed and reuses the hidden owner; ordinary close
retires it. Menu roots can be reused while still live in the same locale; this
is a C# lifetime optimization, not a claim that Python reused root HWNDs. Outside
mouse-down may dismiss the old root before a real tray callback, so reuse is not
promised for every physical click. Cross-surface admission no longer waits for
low-priority native destruction. Generation checks prevent stale Loaded/reveal/
animation/Settings continuations from changing the newer presentation.

Backdrop links/controllers/grain still retire on the UI thread. Timers, native
Closed events and dynamic row/plot callbacks are explicitly detached. Day keeps
the focused XAML tree until framework Close, then clears only saved owned nodes.
No hidden window pool, persistent UI cache, new trim/GC timer or dependency.

Release: 0 errors / 0 warnings (50.63 s). Clean NativeAOT 0/0, no IL2xxx/IL3xxx,
CLR directory 0, no CoreCLR/clrjit payload, stock HIDAPI and no override. Full
serialized native-accounting suite: 4787 passed / 0 failed / 0 skipped; all 4778
preceding cases retained + 9 transition tests. Golden 28659/28659 in both orders.
Core/Tray have no Windows App SDK / UseWinUI, including transitive dependencies.

Exact NativeAOT live check: 33 rapid cycles, all Day/menu reuse, latest-request,
three-level z-order and stale-Settings-race checks PASS. HWND 14 throughout;
USER 153 in every last 10-cycle sample, 152 settled. GDI 317-335 transient, 329
settled. All presentation owners and observation hooks drained; normal Exit 0.
No mouse/keyboard injection, foreground activation or forced QA collection.
The existing approved event-driven memory policy remained active.

Resource limitation: generic kernel handles are NOT on a proven plateau.
The accepted 7FB control itself leaves Composition 5->65 after 30 destroyed menu
windows (+2/window), reproducing the remaining slope before this change. New
candidate settled Composition 487 / total kernel handles 1902 after stress and
captures. This unresolved pre-existing issue is separate from bounded HWND/GDI/
USER counters; no claim that all native resource growth is fixed.

Background WGC: 15 Day switches and 15 menu switches keep each live HWND. Day
recording 3.04 s / 117 processed frames; menu 1.65 s / 90 frames stops WindowHidden, so
menu recording coverage is explicitly partial. 30 frames retained for each;
foreground unchanged, cursor capture off. These checks do not replace the
maintainer's final visual acceptance or constitute a frame-rate benchmark.

EXE: `B554181BBFA1BC8715E770F5526C853FF58B23C61982B56669153282C93BAFA8`.
`D:\Ai\Codex\2026-12-07\halobattery-shell-transition-parity\verified\publish-final-approved\HaloBattery.exe`.
Stock HIDAPI: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`.
Evidence: `D:\Ai\Codex\2026-12-07\halobattery-shell-transition-parity`.
Seven existing source/test-project inputs changed, five inputs added; 696 compiled
inputs pinned. Four documents updated afterwards. Settings/Mica/resize underlay,
What's New, renderer, CardView.CompositionMotion, OwnerAffinityDispatcher,
TrayTrace, grain calibration, providers, runtime knobs and Python inputs remain
exact. The full 842-row matrix suffix is byte-identical.
All own final UI copies exited normally. No Desktop replacement, push or release.
STOP before Stage 4.3. Next: maintainer visual review; underlying Composition
retention is a separate unresolved resource item, not permission to start 4.3.
Reuse completed build/test/capture receipts rather than repeating them.

## Previous accepted candidate - Stage 4.2 persistent Settings Mica and resize coalescing (2026-12-07)

The user explicitly accepted permanent system Mica and its small outer-frame
alpha difference. Settings now applies the native Mica underlay once, keeps it
through resize/hide/show, and synchronizes DWMWA_USE_IMMERSIVE_DARK_MODE with the
effective XAML theme. WM_ENTERSIZEMOVE / WM_EXITSIZEMOVE never toggle Mica.
Documented redirection-bitmap alpha is capability-gated; unsupported setters leave
the native attributes unchanged. Its OS getter is unsupported on this machine,
so the helper tracks only its own set-only state, not a fabricated OS reading.

Extra chrome/drag-region/state-capture/spotlight work is deferred and coalesced
until native resize exits. Essential XAML/CardView layout and the accepted
scroll-thumb clock remain active and unchanged. Lifecycle cancel, hide during
resize, persisted final bounds and reopen/drain passed. No new rendering clock,
frame-extension hack, private compositor API, memory policy or provider change.

Release: 0 errors / 0 warnings, 43.52s. Full serialized native-accounting suite:
4778 passed / 0 failed / 0 skipped; all4749 previous cases retained, 29 new native-
underlay cases. Golden28659/28659 passed forward and reverse, zero pending.
Clean NativeAOT: 0 errors / 0 warnings, no IL2xxx/IL3xxx, PE CLR directory0,
no CoreCLR/clrjit payload; HALOBATTERY_HIDAPI_PATH unset. Core/Tray dependency
boundaries and Gen0MaxBudget=1048576 / minimum4 / ThreadsToKeepAlive=4 unchanged.

Exact NativeAOT live check: left/top resize in dark/light, 100 native steps each,
without mouse/keyboard injection or foreground activation. 387 WGC frame events,
120 retained PNGs pixel-checked: zero opaque black edge bands. During dark native
resize, extra chrome/drag/state/spotlight counters all have delta0. Mica/theme
remain unchanged. Settled before/after alpha is exact in both themes; RGB differs
at only28 pixels (max2) dark and13 pixels (max1) light.

Residual content jitter is NOT eliminated: direct glyph tracking finds maximum
49px deviation at the opposite edge. All25 stale frames with both geometry
matches correspond to the previous native resize step; one top frame remains
uncertain. This is consistent with the separate HWND/XAML presentation pipeline,
not proof of a universal one-WGC-frame bound. No amplitude-reduction claim.
The scripted SetWindowPos check is not a physical mouse sizing-loop test.

EXE: `7FB1434C8595BBF747717524B79722DB1651334C5AC1B758D694A9E6D5514AE3`.
`D:\Ai\Codex\2026-12-07\halobattery-resize-edges-fix\final-persistent\publish-final-approved\HaloBattery.exe`.
Stock HIDAPI: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`.
Evidence: `D:\Ai\Codex\2026-12-07\halobattery-resize-edges-fix`.
Source scope: nine existing Settings/test files plus the new underlay and tests;
693 compiled inputs pinned. Python167/halo643/native8/profiles24/frozen175 exact,
complete842-row matrix byte-identical. Four documents updated after validation.
No Desktop/installed replacement, push, PR update or publication. Own test copies
exited normally; this candidate is not claimed to be running as the ordinary app.
STOP before Stage4.3; next is maintainer review, not another migration phase.
Reuse completed receipts; do not rebuild or recapture without new evidence.


## Previous candidate - Stage 4.2 global log-pipe hang fixed (2026-12-07)

The user's report was a whole-application hang, not merely a stale page. The
actual ordinary B88 process (PID50760/UI thread30224) was captured before any
restart. UI RIP was ntdll!NtWriteFile+0x14; handle0x984 was FILE_TYPE_PIPE.
An 8KiB stack-memory scan resolved with the exact native PDB includes WriteFile,
Console.WriteLine, TrayTrace.Log, MainWindow.TraceScrollDrag and
BeginSpotlightScrollDrag. This is a symbolized stack scan, not a fully unwound
stack. The newly added synchronous verbose drag trace blocked on redirected
stdout, under the shared trace lock, preventing the UI from returning.

Fix: independent bounded console/file queues (64 entries, DropOldest, caller
text capped at2048 chars), lazy dedicated background sink threads and no producer
sink I/O/global lock. No sink join on exit. Disabled sinks create no queue/thread;
unused enabled sinks start no worker. Slow output drops oldest diagnostic lines
instead of blocking the app. No recurring trim/GC timer, package or visual change.

Release: 0 errors/0 warnings (63.21s). Clean NativeAOT: 0 errors/0 warnings,
no IL2xxx/IL3xxx, CLR directory0, no CoreCLR/clrjit payload or loaded modules.
Full native-accounting suite: 4749 passed/0 failed/0 skipped (1m48s); all4742
previous test-name multisets retained, seven new async trace cases. Golden
28659/28659 passed in both orders, zero pending. Core/Tray dependency graphs and
Gen0MaxBudget=1048576 / minimum4 / ThreadsToKeepAlive=4 remain unchanged.

Exact NativeAOT blocked-stdout live check: stdout remained UNREAD until exit;
512 messages were published from the UI in8.36ms. Console pending stayed64,
written stayed23 and drops rose447->449; UI heartbeats took0.52-8.83ms. Actual
Settings opened, closed, reopened and closed while the pipe remained blocked.
Independent file output reached TRACE_PRESSURE_END; file failures0; normal
Exit0, no forced termination. This checks the confirmed global-hang mechanism;
it does not substitute for the user's real fast-thumb input acceptance.

EXE: `F8B171A2DF602229EF84625F6EEF708C2CE2660D68352CB9A51B401BEFEDCD1C`.
`D:\Ai\Codex\2026-12-07\halobattery-hard-hang\candidate\publish-final-approved\HaloBattery.exe`.
Stock HIDAPI: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`.
Evidence: `D:\Ai\Codex\2026-12-07\halobattery-hard-hang` (dump/stack) and
`candidate` (pins, builds, tests, unread-stdout receipt, recovery session).

Relative to B88 only TrayTrace.cs and the authenticated FeatureLiveChecks.cs
changed, plus AsyncTraceDispatcher.cs and its test file. All other1192 accepted
inputs were exact before the four documentation updates; Python167/halo643/
native8/profiles24/frozen175 and the complete842-row matrix remain exact.
No HICON, typography, tooltip, flyout/menu material/layout/animation, provider or
runtime-knob implementation changed. No Computer Use, input injection, capture,
Desktop replacement, push or publication occurred.

PID50760 was already absent in a full host-context process/CIM inventory; it was
NOT killed by the agent. Its isolated manual-check profile was saved with SHA
before launching the fixed ordinary/non-Demo copy (PID49056 at02:16:08+07), same
profile, no QA endpoint. Loaded EXE path/SHA and stock HIDAPI verified; process
alive/responding, native modules without CoreCLR/clrjit, real polling updated
its history. Stdout drains to disk via a bounded copy buffer in the launcher.
This is not a new long-run memory result. Physical fast-thumb acceptance remains
pending. STOP before Stage4.3; do not repeat completed builds/captures on recovery.

## Previous candidate - Stage 4.2 native scroll drag, superseded by log-pipe fix (2026-12-07)

Accepted input base: optical 1A3CEFC5 / 4732 tests. The prior scoped Rendering
clock fix remains byte-identical to CEB; it was not rolled back. The user again
reports sticking pages during rapid native scrollbar-thumb dragging.

This candidate binds pacing to the actual Thumb.IsDragging/DragCompleted owner,
not only a PointerId. Root release/cancel/capture checks are deferred once and
coalesced, generation/pointer/owner validated before reading the native object;
a still-dragging owner keeps its clock. Native completion/unload and lifecycle
reset detach the owner. Track-only input can promote to a real thumb session;
popup markers are cleared with their session. No offsets, styles, materials,
fonts or animations are changed; no new recurring timer or input capture.

Release: 0 errors/0 warnings, 43.41s. Clean NativeAOT: 0 errors/0 warnings,
no IL2xxx/IL3xxx, CLR directory 0, no CoreCLR/clrjit payload; stock HIDAPI exact.
Full native-accounting suite: 4742 passed/0 failed/0 skipped, 1m39s; all 4732 previous
test-name multisets retained, +10 capture-lifecycle tests. Golden 28659/28659 in
both orders. Core/Tray remain free of Windows App SDK / UseWinUI, including
transitive graphs. Gen0MaxBudget=1048576 / minimum4 / ThreadsToKeepAlive=4 unchanged.

Exact native fixtures EN/RU: four pages each, 60 alternating native ChangeView
requests per page, offset==bar value after settle; 480 requests total. No extra
Rendering listener was installed during those requests. The production clock
was separately exercised synthetically: 27 ticks active, 0 after end; foreign
pointer ignored. Both own fixture processes exited 0. These are native view-
plumbing and synthetic lifecycle checks, NOT a real thumb-capture reproduction.
The user's physical fast-drag acceptance remains REQUIRED/pending. Do not mark
this intermittent report resolved from those fixture results alone.

EXE: `B88D20DEA5C8E106BAE3C1C9D8F609BDD6888E595DD4849DC552EF56FF6EC8B8`.
`D:\Ai\Codex\2026-12-07\halobattery-scroll-drag-recovery\publish-final-approved\HaloBattery.exe`.
Evidence: `D:\Ai\Codex\2026-12-07\halobattery-scroll-drag-recovery`.
Six source/test inputs changed/added; one exact pure Compile link, no packages.
All frozen Python167 / halo643 / native8 / profiles24 / frozen175 unchanged. The accepted
optical version lift and all ToolTip files remain exact. The 842-row matrix is
unchanged. Four repository documents updated only after build/test validation.
No Computer Use, input injection, activation, screen capture, real-device polling,
Desktop replacement, other-process shutdown or publication occurred. The user
copy previously observed as PID512 at optical 1A3 was not touched.

Next: user exits older ordinary copy and launches the new ordinary EXE with
`--verbose --profile-dir 'D:\Ai\Codex\2026-12-07\halobattery-scroll-drag-recovery\manual-check'`, opens Settings and tests genuine
rapid thumb reversals. The manual profile is isolated; its updates/notifications
are disabled for this check, with no change to default app behavior or user
settings. No manual candidate has been launched yet. STOP before Stage 4.3.

## Previous UI candidate - direct-open checks only (2026-12-06)

Single authoritative report: `docs/migration/phase4-stage2-settings-parity.md`.
Settings now has localized control/action tooltips. Collapsed navigation and
footer glyph tips are right-anchored with an 8 DIP gap; all 16 EN/RU live cases
passed at 125%, center error at most 0.501 physical px. Expanded navigation has
no redundant tips. Six-page EN/RU control coverage and close/reopen passed.
What's New has a padded release-notes chip with actual keyboard-focus chrome;
version size is 24.455112 DIP on the wordmark's shared baseline. Native captures
show equal 22 px digit / rounded lowercase bands. The report explains the 1 px
face-overshoot difference and the two-HWND WGC tooltip capture provenance.

Release: 0 errors / 0 warnings, 1m23.71s. Clean NativeAOT: 0 errors / 0 warnings,
no IL2xxx/IL3xxx, PE CLR directory zero, no CoreCLR/clrjit payload or live modules.
Full native-accounting suite: 4707 passed / 0 failed / 0 skipped; all 4697 prior
cases retained, ten new UI cases. Golden: 28659/28659 in both orders, zero pending.
Core/Tray remain free of Windows App SDK / UseWinUI directly and transitively.
No packages added. Runtime project and Gen0MaxBudget=1048576 / minimum 4 /
ThreadsToKeepAlive=4 remain exact to CEB7. All requested frozen source hashes
and the 842-row matrix suffix are unchanged.

EXE SHA-256: `5656226400031C4B0C2FC361FD7BA7BCD89FD059A7E8E0AC80ADD581CB4D9564`.
`D:\Ai\Codex\2026-12-06\halobattery-ui-finish\publish-final-approved\HaloBattery.exe`.
Stock HIDAPI: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`.
Exact isolated Demo PID 31524 was verified loaded and exited normally with code 0.
No candidate remains running. Evidence: `D:\Ai\Codex\2026-12-06\halobattery-ui-finish`.
No Desktop replacement, user-profile change, push, PR update or release.
The preceding CEB7 real-device memory results remain historical and were not
relabelled as checks of this UI-only candidate. STOP before Stage 4.3.

## Previous verified result - Stage 4.2 real-device memory (2026-12-06)

Single authoritative report: `docs/migration/phase4-stage2-settings-parity.md`.
The 842-row matrix (316 Fixed / 501 OK / 25 Intentionally changed) and accepted
percentage pixels remain unchanged. Background UI admission uses the existing
native owner. NativeAOT uses the portable pool, minimum 4 / keep-alive 4, with
adaptive maximum 32767. Gen0MaxBudget=1048576 is unchanged.

Release: 0 errors / 0 warnings, 39.76s. Clean NativeAOT: 0 errors / 0 warnings,
no IL2xxx/IL3xxx, PE CLR directory zero, no CoreCLR/clrjit payload.
Full native-accounting suite: 4697 passed / 0 failed / 0 skipped, 1m38s.
All preceding 4666/4690/4695/4697 test multisets remain; golden 28659/28659 passed
in both orders. Core/Tray remain free of Windows App SDK / UseWinUI directly and
transitively. Renderer268, Python167, halo643, native8, profiles24 and frozen175
SHA checks pass. No visual implementation was changed.

EXE SHA-256: `CEB7D7A5179F056E03CEBC5F26B6172E3A5993217C8563811DBF235B4043B176`.
`D:\Ai\Codex\2026-12-06\halobattery-clean-memory\k4-final\publish-final-approved\HaloBattery.exe`.
HIDAPI: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`.

Actual Iconify Apply and the persisted 80px preview passed, followed by five
percentage and five glyph flyout/menu cycles, including three menu levels.
The 600.037s run recorded 91 samples / 0 violations: Private+2.809MiB,
WS+29.152MiB after the event trim, handles+11, GDI flat. A later passive 300.219s
with no internal requests recorded Private+0.465MiB, WS+0.809MiB, handles-22,
GDI flat / USER+1. No forced GC or additional trim; Gen2 stayed 15. Small drift
remains; these are not all-zero or lifetime-leak claims. Four fake blocked heads
allowed healthy publication in 811.285ms with complete cleanup and no timeout;
that pressure check was outside both normal-memory intervals.

Exact native probe: exit 0, valid JSON, 23 HID interfaces; Beast X Max100%,
HQ60 50%, S24+86% online. Other expected hardware was inactive. PID34260 exited
normally with code 0; no test copy remains. No Desktop/installed replacement,
user-profile changes, push, PR update or release occurred.

STOP before Stage 4.3; await maintainer direction. Longer soaks and the real
installer are not inferred. Full minute tables and proofs are in the report's
evidence root. Older dated results below describe historical candidates.

## Previous accepted result - Stage 4.2 percentage parity (2026-12-06)

Single authoritative report: `docs/migration/phase4-stage2-settings-parity.md`.
It includes all accepted Stage 4.2 work and the full 842-row matrix (316 Fixed /
501 OK / 25 Intentionally changed), plus the latest direct Python 1.18 percentage
raster correction. Older dated snapshots remain historical.

Release: 0 errors / 0 warnings, 46.71s. Clean NativeAOT: 0 errors / 0 warnings,
no IL2xxx/IL3xxx, PE CLR directory zero, no CoreCLR/clrjit payload/live modules.
Full serialized native-accounting suite: 4666 passed / 0 failed / 0 skipped,
1m43s; all 4584 preceding cases retained, +82 independent Python parity cases.
Golden: 28659/28659 in both orders, zero pending. Core/Tray remain free of
Windows App SDK / UseWinUI directly and transitively. Stock HIDAPI and the
approved Gen0MaxBudget=1048576 are unchanged.

EXE SHA-256: `0BB38A5924F1C6910BEBAADB141E852B7611E1342DC6E4EF503ACC6F14D9F6D5`.
`D:\Ai\Codex\2026-12-06\halobattery-percent-python-parity\publish-final-approved\HaloBattery.exe`.
HIDAPI: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`.

Percentage source parity now uses exact segoeuib.ttf, Python BASIC-style integer
advance-inclusive fitting, a fixed 256x256 Alpha8 master and matching BOX byte
rounding. Explicit Skia unhinted grayscale rendering replaces implicit flags.
Requested 16/20/24px comparison mean BGRA error is 6.8684 -> 1.1964 /255;
small Skia/FreeType residual remains. 1:1/4x sheets are saved in the evidence
root's comparison directory. Old C#-to-C# 56-frame evidence is no longer described
as Python parity. The first after-export resolved an old DLL and is rejected;
only csharp-after-verified (Core02B18C) is accepted.

Only two of 683 pinned production files changed: IconRenderer.Percentage.cs
and its numeric integration in IconRenderer.cs. All other681, the167 Python
modules, halo tree643, native8 and additional frozen175 checks match. DrawGlyph,
DrawSvg, RenderPillowRing and HICON stay unchanged; 120 glyph/ring outputs exact.
Settings/flyout/materials, providers and approved memory policies are untouched.

Exact NativeAOT ordinary QA PID40516: three real registered icons (88/60/34),
Settings unloaded, no Demo, existing opt-in nonce state sampling only. Loaded
EXE/DLL SHA/path verified; orderly Exit0. No verification app remains running.
An optional non-QA relaunch was not executed because automatic approval review
failed with HTTP403; this is a review-service failure, not an unsafe-action
verdict. Do not retry/bypass it autonomously. A manual launch command using the
existing isolated percentage-enabled profile is in the canonical report.

No Desktop/installed replacement, push, PR update or release. Exact next:
await maintainer visual review of percentage parity; STOP before Stage4.3.
Sustained near-zero Working Set and real installer validation remain unproven.
No code/build/test repetition is needed unless new evidence or edits require it.

## Follow-up - TaskSlinger Strings observation (2026-12-06)

The maintainer clarified the reported large jump followed TaskSlinger Strings.
External post-scan observation of exact0BB38/PID54836: five minutes, private
commit231.98->234.85MiB, totalWS784.82->787.20MiB; most extra residency is shared
DLL/font/mapped data. USER109->133 and handles1590->1755 remain unexplained;
no absolute-zero-leak or clean controlled idle-plateau claim. Profile percent
was false at observation; existing process had no QA endpoint, so no internal
GC/generation data was available. See the same canonical Stage4.2 report and
D:/Ai/Codex/2026-12-06/halobattery-idle-leak/RESULTS.md for table/limits.
Temporary QA-only GC metadata edit reverted byte-for-byte. All683 compiled
inputs exactly match accepted0BB38; no app fix or new accepted EXE. Intermediate
8202 diagnostic build had IL2026/IL3050 and was never run; marked REJECTED.
No new full-suite/0-warning result is claimed. Original user process disappeared
after the measurement, exit code not captured. No restart/kill/Desktop change.
Exact next: await maintainer steering; STOP before4.3. Reproduce in a new
controlled run without Strings only if further idle-memory work is requested.

## Historical verification snapshots

## Current state - approved NativeAOT Gen0 policy verified (2026-12-06)

Implemented the maintainer-approved one-project exception: NativeAOT-only
RuntimeHostConfigurationOption System.GC.Gen0MaxBudget=1048576 in
ui/HaloBattery.Settings/HaloBattery.Settings.csproj. Exactly one ILC knob;
no external targets or budget environment override. Independent static review PASS.
Only that project changed among643 compiled inputs; other642 unchanged. Core/Tray
remain without AppSDK direct/transitive; native/HICON/visuals/Python unchanged.

Final EXE SHA-256: `82BB273F7E030C45CA4F8C9F484561C47F5DBE75EF2766E88BA7A48C43BA783C`.
Path: `D:\Ai\Codex\2026-12-05\halobattery-idle-memory\gc-policy-final\publish-final\HaloBattery.exe`.
Release:0 errors/0warnings52.76s. NativeAOT:0errors/0warnings/noIL2xxx/IL3xxx,
PE CLR directory0 and no CLR payload. Patched HIDAPI SHA-256:
73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2.
Full serialized **4083 passed/0failed/0skipped**,2m27s, all prior4083 retained;
golden28659/28659 both orders,0pending. Headless final probe Exit0 in17.702s
with --timeout120, HID23, no XAML/CLR observed. Real HQ60=70%, Flow100=51%,
controller=40%, cached offline S24+=9%.

Exact-final ordinary app checks PASS: early startup close, repeated pending-save
close, one HWND/view restoration,3 reopen-close races, actual Iconify
Apply->immediateExit->restart->HICON/80px preview->reset. New final normal-profile
five-cycle+120s check PASS: all pages/card/binding references released, same HWND,
hidden refresh suppressed and catch-up before show; exactly6 event-driven trims,
no diagnostic forced GC. First open927ms, repeats49-131ms.
Final private WS15.71MiB, private commit230.86MiB;
last120s WS delta+9.91MiB, commit delta+1.98MiB.
The first short-check driver failed on a pre-existing constant alias, not a
proven hidden refresh. Its files remain in qa-memory. A unique-sentinel test with
stronger hidden-state counters was then rerun; no application source changed.
This short final-EXE check does not establish a sustained RAM plateau. The earlier
8E temporary-policy900s measurements stay separate; near-zero continuing
Working Set growth remains UNPROVEN. Main GC dictionary was not read back;
compiled knob and prior tiny NativeAOT mechanism readback were verified.

All owned verification processes exited0. No Desktop/installed replacement,
publication or Stage4.3. Approved existing event-driven trim policy unchanged;
no recurring trim, forced-GC timer, memory hard cap or provider interval change.
Evidence and manual launch command: `D:\Ai\Codex\2026-12-05\halobattery-idle-memory\gc-policy-final\RESULTS.md`.
Exact next: await maintainer steering; do not replay completed checks without new
changes or evidence. Earlier current-state entries below are historical.

## Current state - Bluetooth lifetime fix / bounded GC experiment (2026-12-06)

The approved three-file Bluetooth transport fix is implemented and functionally
verified. One lazy dedicated MTA thread replaces repeated per-root apartment
setup. Cancellation drains native operations; bounded disposal never frees active
references or admits a replacement while the retiring thread is alive. An
independent review found and verified the fix for the linked-token admission race.
Exactly one named MTA thread, with the same OS thread ID, was observed early and
late in the ordinary run. Provider cadence/protocol and all visual assets remain
unchanged. STOP before Stage 4.3. Desktop, installed app and remote Git unchanged.

Default NativeAOT EXE: `A153A1CED2BF3B4ECBACAAD57DF802686CA22A74C38BB174B12539A38811EF6C`.
Release: 0 errors / 0 warnings, 1m11.94s. NativeAOT: 0 errors / 0 warnings,
no IL2xxx/IL3xxx or CLR. Core/Tray remain without Windows App SDK. Default patched
HIDAPI SHA-256 is 73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2.
Full serialized suite: **4083 passed / 0 failed / 0 skipped**, 2m54s; all 4061 prior
cases retained, 28659/28659 golden observations in both orders. The 22 new cases
cover MTA queue, cancellation, ownership, failure and retirement semantics.
Headless probe and exact-native early/double close, one-HWND/view restoration,
three reopen-close races, Iconify Apply->Exit->restart->HICON/80px/reset passed.

**Near-zero continuing RAM growth remains UNMET.** The default five-cycle+600s
run ended at 45.13 MiB private Working Set and
232.22 MiB private committed bytes.
In its last 300s, private WS increased 14.44 MiB
(slope 1.566 MiB/min). The MTA fix alone does not establish a RAM benefit.

A process-local 1MiB Gen0 allocation-budget experiment on the same EXE ended at
15.56 MiB private WS, with
0.344 MiB private-commit growth in its last 300s. A spontaneous
residency drop occurred; the endpoint is not a permanent-RAM guarantee. Device
inventories also differ, so this is not a matched causal comparison.

Temporary compiled-policy EXE (external D:-only targets, repository projects
unchanged): `8E701286262D782DF0CAE2CC57024A7C53632A7246E6842EA0D90C26C64DEFC3`.
Native build 0/0, exact ILC runtime knob 1048576, no CLR. Tiny NativeAOT GC readback
confirmed the compiled setting without environment override; the main EXE's GC
dictionary was not read back. Exact compiled EXE early/double close, three races,
Apply/Exit/restart/HICON/80px/reset all passed, Exit0. Probe Exit0 in17.505s with
supported --timeout120; its initial failed probe exhausted the default15s global
sequential-provider deadline on Razer HID timeouts (failure evidence retained).
The compiled-policy five-cycle+900s ordinary Bluetooth-enabled measurement is
COMPLETE, driver27827 / launcher16170 both Exit0. All five pages unloaded, same
HWND, hidden refresh/catch-up verified; exactly6 event-driven trims, no diagnostic
forced collection or native animation frames. First Settings open857ms, repeat
opens92-203ms. Final private WS28.73MiB, private
commit223.98MiB. Last300s commit delta+0.328MiB,
OLS slope-0.161MiB/min, range2.02MiB.
Last300s WS endpoint delta-3.20MiB but OLS
slope+0.443MiB/min and range32.73MiB:
there was an additional residency collapse/re-warm without an extra application
trim. The low endpoint does NOT establish near-zero continuing WS growth.
GC committed memory at end7.77MiB; current managed heap
5.08MiB. CPU25.23s over the complete run.
Five-close GDI was65 throughout, final62 as device inventory changed5->4.
This differs from the default run's inventory; no causal absolute-RAM percentage
is claimed. No GC policy has been permanently adopted; project-file exception
approval is required before embedding it in the repository. No recurring trim,
periodic forced GC, hard Working Set cap, UI/provider/native-DLL change or release.

Evidence: `D:\Ai\Codex\2026-12-05\halobattery-idle-memory`.
[Full report](docs/migration/idle-settings-memory.md).
Authorized MTA implementation and verification are complete; near-zero continuing
RAM growth remains unproven. Temporary compiled GC policy is not the repository
default. Review the completed results before expanding source scope. All owned
verification processes exited0. Never replay completed checks without a concrete
new reason. Earlier current-state entries below are historical.

## Current state - Ordinary Settings retirement / idle-memory followup (2026-12-06)

Functional verification passed on NativeAOT EXE `8AA1FB5C19A0996A2B0AB76A95EB2979F9234EAB2870AE33736E382D5D7BA1A8`; complete five-cycle / 300s
ordinary-memory run finished (24.20 MiB private WS, last120s +1.44 MiB). The extended
600s idle check also grew:33.50MiB private WS, last300s +3.87MiB. Current-code
process-local GCConserveMemory=9 comparison is in progress. **Near-zero Working Set growth is NOT yet
established. STOP before Stage 4.3.** No Demo evidence is used for this followup.

Settings hides release the page while keeping one HWND; repeated-close and early
splash-close races are fixed. Custom-icon Apply/Exit/restart/reset, scroll/expansion
restoration and three cancellation races pass. A maintainer-approved canonical
snapshot optimization reduced allocations 70.29% in a fake 98-provider comparison;
this is not a Working Set claim. No scheduler timing/provider/visual changes.

Release 0 errors / 0 warnings; full serialized **4055 passed / 0 failed / 0 skipped**,
all 4049 retained; golden 28659/28659 both orders, 0 pending. NativeAOT 0/0, no IL2xxx/IL3xxx,
no CLR; Core/Tray no AppSDK; default patched HIDAPI 73216E18... unchanged. All own
completed checks exit0; Desktop/installed copies untouched. No publication.

[Current report](docs/migration/idle-settings-memory.md). Evidence
`D:\Ai\Codex\2026-12-05\halobattery-idle-memory`.
Exact next: finish coordinator-gc9 ordinary five-cycle +600s comparison, record the
actual plateau/growth without post-trim-minimum claims, finalize report/state.
Earlier current-state sections below are historical. Reuse completed checks;
do not ask the obsolete old-copy-close question again.

## Current state - Iconify and What's New restored (2026-12-05)

Implementation and local verification complete; **STOP before Stage 4.3**, visual acceptance pending. Original Google Sans Flyout and accepted shell visuals remain unchanged. Manual/automatic What's New, EN/RU, offline-name/verified-cache Iconify search, apply/reset, selected native HICON and 80px preview restored in the unified process. Accepted writes drain before Exit.

Maintainer explicitly approved general Settings-close repair without visual changes: one lazy hidden/reused window, gallery/preview caches released on hide, full destruction at Exit. Final five-cycle GDI: **326 -> 326 -> 326 -> 326 -> 326**. Private bytes still grew 15.51 MiB from cycle 1 to 5; near-zero private growth is NOT claimed. Raw values and limits are in the report. No recurring trim or claim that working-set trim lowers private allocation.

Release: 0 errors / 0 warnings, 38.82s; full serialized **4011 passed / 0 failed / 0 skipped** (all 3906 mandatory and 3923 starting cases retained, +88 new). Golden: 28659/28659 in both orders, 0 pending. Clean NativeAOT: 0 errors / 0 warnings, no IL2xxx/IL3xxx or CLR; default HID override unset. EXE `DF49C3E148C04E07326BF57E12A12E050A81FD8B93AA224A8E1667D5193475AC`; HIDAPI `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Final native apply->Exit->restart->restore and headless probe passed; EN/RU dark/light captures were background WGC with unchanged foreground. All owned verification processes exited; Desktop untouched.

[Full report](docs/migration/phase4-stage2-iconify-whatsnew.md). Evidence `D:\Ai\Codex\2026-12-05\halobattery-iconify-whatsnew`. Protected/frozen manifest exceptions are explicit in that report; all Python/halo/provider/JSON/native/fonts/materials/renderer data remain frozen. No installation, push, tag or release. Earlier current-state entries below are historical. **Exact next step: maintainer checks this candidate; do not begin Stage 4.3 or replay completed tests.**

## Current state - Original pre-typography Flyout restored (2026-12-05)

The maintainer requested an earlier rollback again. **Current Flyout is the original4.2b version before all4.2c/d/e typography work**, not the hinted Google Sans rollback below. BatteryDayWindow.cs exactly matches halobattery-typography/before, SHA6812A57BA04972B2A103424A8A0E5A72FB1A021806D4CDCB50CE7A8C33E7F0FE. Original unhintedopsz18 GoogleSans400/500 assets restored under newUIAssets/OriginalDayFonts; all643halo bytes remain untouched. OneContentpath repackages those2TTFs+notices at existingURIs. No laterweight/snap/LayoutUpdated policies remain in Flyout. Menu source/currentSegoe600/400+Small400 unchanged; shared policy nowMENUONLY.

Release0errors/0warnings40.60s; serialized.NET **3923passed/0failed/0skipped**,1m29s,3906mandatory+17currentcases. Golden28659/28659bothorders0pending. CleanNativeAOT0errors/0warnings/noIL2xxx/IL3xxx/noCLR, defaultHIDoverrideunset. EXE `4EF4D69A30AB0661257153182CF443CEDCDEE45532D8FBAA2ECE230BE52A62B4`; HIDAPI `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. ExactNativeDemoPID34040 eightEN/RUlight/darkcaptures,exit0,noownGUIleft; day450x309/menu225x293/gap15px=12DIP. Archived backdrop differs despite matching material parameters; use fresh afterPNG and exact source/font hashes, no falsepixel-equalityclaim. Protected311/Python167/halo643/24JSON/native8/preview208 unchanged; noDesktop/install/downloads/push/release.

[Original rollback report](docs/migration/original-google-sans-flyout-rollback.md). Evidence `D:/Ai/Codex/2026-12-05/halobattery-original-flyout-rollback/`. **STOP before Stage4.3.** Earlier rollback notes are historical. Next: maintainer checks this original candidate. Do not reapply later typography changes without a new request or repeat completed verification without new evidence.

## Current state - Google Sans Flyout restored (2026-12-05)

The maintainer clarified the rollback target: **the earlier Google Sans Flyout, before Segoe**, not the preceding system-font4.2d rollback. BatteryDayWindow.cs exactly matches the saved hinted Google implementation (source SHA `CB332F6C3E10362FE094C584F069E03FFB46E753AE9D3B3A52B8485870DF29B6`). Its full typography/layout/physical text alignment are restored. Existing400/500 UI fonts and original500 Display outlines are repackaged with notices via one restored UI Content item; no font assets or halo sources were changed/downloaded. Current Segoe context-menu source and600/400/Small400 styles remain unchanged. Do not reapply the rejected Segoe/Fluent Flyout changes without a new request.

Release0errors/0warnings45.58s; full serialized.NET **3955passed/0failed/0skipped**,1m26s, all3906mandatory+49currenttypographycases. Golden28659/28659bothorders0pending. CleanNativeAOT0errors/0warnings/noIL2xxx/IL3xxx/noCLR, defaultHIDoverrideunset. EXE `52638E0F0793B2AE5FCEB3CA74C9BF1C0558285C7FBD962D01F0CCB23B1C107F`; HIDAPI `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. ExactNativeDemoPID40568 eightEN/RUlight/darkcaptures,exit0,noownGUIleft; day450x309 matchesGoogle reference, menu225x293 preserved,gap15px=12DIP. Older ordinarytestcopy leftalone; noDesktop/install/downloads/push/release. All311protected/167Python/643halo/24JSON/native8/preview208 unchanged; UIprojectonlyonefontContentitem, menu source unchanged.

[Rollback report](docs/migration/google-sans-flyout-rollback.md). Evidence `D:/Ai/Codex/2026-12-05/halobattery-google-flyout-rollback/`. **STOP before Stage4.3.** Next: maintainer checks the Google Sans candidate. Previous rollback and4.2e notes below are historical. Reuse completed verification unless new changes justify repeating it.

## Current state - Flyout rollback to 4.2d (2026-12-05)

The maintainer rejected the4.2e Flyout appearance and explicitly requested a full rollback. **BatteryDayWindow.cs and PlotDiagnostics are restored to the exact pre4.2e4.2d sources.** Flyout typography400/500, legend/header/axis alignment and original grid rendering are back. Do not reapply4.2e Flyout changes without a new request. Context-menu4.2e typography/colors are retained independently (heading600, ordinary400, Small detail400); one call now uses a dedicated menu binding.

Release0errors/0warnings45.55s; full serialized.NET **3940passed/0failed/0skipped**, all3906mandatory+34currentpolicycases. Golden28659/28659bothorders0pending. CleanNativeAOT0errors/0warnings/noIL2xxx/IL3xxx/noCLR, defaultHIDoverrideunset. EXE `4DC4C5A1F8CC59CDD52C0F1D7403BD5EDDFC8EB367D8BA6AD1BBB52C5888223C`; HIDAPI `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. ExactNativeDemoPID22312 eightEN/RUlight/darkcaptures,exit0,noownGUIleft; day matches4.2d reference and menu4.2e reference. No cursor/systemkeyboard/hardware use. Allprotected311/Python167/halo643/24JSON/native8/project41/preview208 unchanged; source/ABI/version boundaries preserved. NoDesktop/install/downloads/push/release.

[Rollback report](docs/migration/phase4-stage2e-flyout-rollback.md). Evidence `D:/Ai/Codex/2026-12-05/halobattery-flyout-rollback/`. **STOP before Stage4.3.** Next: maintainer checks the restored candidate. Previous4.2e verification below is historical and does not mean its Flyout was accepted. Do not replay completed checks absent new evidence.

## Stage 4.2e - Fluent typography and 1px graph guides (2026-12-05)

Implementation, tests and exact NativeAOT synthetic verification COMPLETE; maintainer visual acceptance pending. **STOP before Stage 4.3. No Python/halo cleanup authorized.** This supersedes the4.2d current-task notes below.

- Small/Text/Display roles with400/600; flyout and menu headings600, ordinary menu400. CJK/legacy fallbacks preserved. Actual DirectWrite432cases confirm opsz8/10.5/36 and unsynthesized400/600. Actual WinUI500/600 captures differ;600 selected after comparison, distinct from WSS500 matching behavior.
- Header/legend/axis optical alignment; three real Line guides use1/raster thickness, local half-pixel centers and absolute snapped top edges. User explicitly approved ONE PlotDiagnostics predicate change Y2==0 -> Y1==Y2. No Rectangle or fake guides. Native125% all100/50/0 and flat frame each1physicalrow; axis cap centers0px offset. Legend1.459..1.533px below dots before ->0.421..0.597px above after (half-pixel residual reported, no false exactzero). No frame/material/grain/shadow/animation/click/lifecycle change.
- Release0errors/0warnings40.67s. Full serialized.NET **3942passed/0failed/0skipped**,1m29s; all3906mandatoryTRXbaseline retained+36currentpolicycases. Golden28659/28659bothorders,0pending. CleanNativeAOT/defaultHIDoverrideUNSET0errors/0warnings/noIL2xxx/IL3xxx/noCoreCLR/clrjit. EXE `E44EF5FF492840C8F0F6F65755C30C9B7F79BF905AC3636D2623AF700BB21188`; HIDAPI `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Core/Tray direct+transitive boundary PASS; allcsproj unchanged.
- ExactNativeDemoPID5736 eightEN/RUlight/dark day/menuPNG viaDemoAPI/UIA, noinputcapture/hardware; loadednoCLR,exit0,noownGUIleft. Reused eight actual4.2dBEFORE. Day450x310/menu225x293 unchanged; gap15px=12DIP; allfrozenstyleparameters match. 4xNNlegend/grid/frame/headercrops and pixelprofiles saved. Actualscreens125%; otherDPIgeometry unit-tested, not falsely claimed as screenshots.
- All311protected/167Python/643halo/24JSON/native8/project41/preview208 unchanged. Of366shell only permittedWindow/Menu+oneapproveddiagnosticpredicate differ. NoDesktop/install/downloads/installer/commit/push/tag/release; existinguserrealapp untouched.

Full report [phase4-stage2e-fluent-consistency.md](docs/migration/phase4-stage2e-fluent-consistency.md). Evidence `D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/`. Exact next action: maintainer visual acceptance using report commands; **STOP before4.3**. Reuse completed logs/captures, do not repeat without new evidence.

## Stage 4.2d FINAL - Unified system Segoe typography (2026-12-05)

This supersedes the earlier hinted Google Sans4.2d iteration by explicit maintainer decision. Implementation, tests and bounded exact NativeAOT GUI verification COMPLETE; manual visual acceptance pending. **STOP before Stage4.3. No Python/halo cleanup authorized.**

- Canonical `Segoe UI Variable Text, Segoe UI` on ALL flyout text incllarge charge and information body/title; explicit400/500, existingDIPsizes/colors/layout-rounding/opticalmargin preserved. Menu already uses sharedpolicy and now400/header+rename700 samefamilybothEN/RUthemes. CJKscriptfallback preserved. Frozenlegacy modelGoogleSans data-token normalizedbyWindow, nofilefontbinding.
- ManualTranslateTransform/PixelTranslation/textalignmenthandlers/LayoutUpdatedremoved. Existingtime-labelinwardCanvasclamp andshellanimations/geometry preserved. UIcsprojONEContentlineGoogleDayFonts/noticesremoved; freshRelease/publishnoneGoogleSansTTF/DayFonts, otherfont/icon/licenseSHApreserved. ALL643halo files including9fontassets and167Python unchanged; nodownload/install.
- Release0errors0warnings(initial42.88s;finalincremental33.02saftertest-onlyoptionalpublishguardfix). Fullserialized.NET **3935passed/0failed/0skipped**,1m28s. ALL3906pretypographybaselineTRXcasespreserved+29currentpolicytests; obsolete43font/hint/snapcasesreplacedperlatesttask. Golden28659/28659bothorders,26500individual+2159grouped,0pending. TestenvexplicitPUBLISH_ROOTexecutesrealpublishchecks; genericCIwithoutpublishsupported.
- CleanNativeAOT/defaultHIDoverrideUNSET0errors0warnings/noIL2xxx/IL3xxx/noCoreCLR/clrjit. EXE `FBAB084F1E84EEF812921F3DE6E5CB1C1E33E0C875D865BE01795072EF694B5D`; source/publishedHIDAPI `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Core/Tray direct+Release/AOT graphs WindowsAppSDK/UseWinUI-free; noDepschange.
- ExactNativeDemoPID42208 eightAFTERPNG ENRUboth-themesday/menu, noCLRloaded,exit0, noownGUIleft; UIAutomation/DemoAPI no cursor/systemkeyboard. BEFOREreusedactual4.2cAFTEREXEDC3052...notprevioushintedcandidate. Actual125%flyout450x310vs309(font-metric+1px),menu225x293exact4.2c,gap15px=12DIP. Noobservedclipping; parametersmatched. Eight1:1pairs+optional4xNNcropscomparison/. Background/time/focusvary,nopixel-equalityclaim. Demo72%22honly;53%/noETA andhovernotarbitrarilydrivenbyAPI. Supplementalread-onlyfontadvancecheck53/100+longENRUlabels>71DIPmargin; notWinUIhovercapture.
- All311protected/167Python/643halo/24JSON/native8/providers/golden/208previewunchanged. Of366shellonlypermittedWindowtypography; policy/newtestsseparateallowed. Menuimplementationunchanged; project41onlypermittedUIContentline. NoSettings/HICON/Iconify/preview/diagnostics/material/grain/frame/shadow/animation/click/lifecyclechange; noDesktop/install/installer/push/tag/release.

Full report [phase4-stage2d-segoe-typography.md](docs/migration/phase4-stage2d-segoe-typography.md). Evidence `D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/`. Exact next action: maintainer visual acceptance; synthetic and normal isolated launchcommandsinreport. STOPbefore4.3. Reuse completed logs/captures, do not repeat builds/tests absent new concrete evidence.

## Historical superseded Stage 4.2d - Hinted Google Sans UI and tray menu (2026-12-05)

Implementation, automated tests and bounded exact NativeAOT GUI verification COMPLETE; maintainer visual acceptance is pending. **STOP before Stage 4.3. No Python removal authorized.** This section supersedes older current-task notes below.

- Pinned official Google Sans input SHA D0A87D... verified; actual fvar opsz17/default18/max18, wght400..700, GRAD-50..200. No glyph hinting upstream. Exact OFL1.1/copyright has no RFN; TRADEMARKS preserved. Only authorized fonttools4.60.1 and official ttfautohint1.8.4 onD, no C: installation/new application dependency.
- UI opsz17/GRAD0 weights400/500/700 now have853/854/849 genuinely hinted glyphs (fpgm3596/prep225/cvt238/gasp15),979codepoints inclU2212; U202F absent upstream uses fallback. Real700 for menu header/rename, no synthetic bold. Large percentage uses unchanged opsz18 glyf/hmtx under distinct internal HaloBattery Display resource identity. Not a separately found official Google Sans Text family.
- qsq selected after real WinUI qsq/nsn/ssq and no-snapping comparison; bounded physical snapping retained. Pixel differences modest, no universal perceptual-cure claim. Three UI typography files only; no material/grain/frame/shadow/animation/click/lifecycle changes. Menu now hinted Google Sans in both themes/ENRU; system symbol/CJK fallbacks retained.
- Release0errors/0warnings46.12s. Full serialized.NET **3949passed/0failed/0skipped**,1m25s. ALL3940baseline cases accounted for (3939sameTRXnames+oneexplicitDisplayargumentidentityremap),9new. ALL28659golden bothorders (26500individual+2159grouped),0pending. Testenv explicitlychecksrealpublish-final font/notices;12Release/publishSHAchecksPASS. No old test removal/filter/skip.
- Clean NativeAOT/default HIDoverrideUNSET0errors/0warnings/noIL2xxx/IL3xxx/noCoreCLR/clrjit. EXE `C014FE808268DB76AA9ACEF43E0E207F69FD29ADBAD25899C1BF114854BB835F`; defaultsource/publishedHIDAPI `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Core/Tray direct/transitive graphs remain WindowsAppSDK/UseWinUI-free; allcsproj unchanged.
- Exact native Demo PID44604 captured8losslessAFTER ENRU dark/light flyout/menu, with8reused4.2cBEFORE. UIAutomation/DemoAPI no cursor/systemkeyboard. Native loaded noCLR, exit0, noownGUIleft. Actual125% flyout450x309; menu225x284 (old225x293, font-metric height only); gap15px=12DIP. No observed clipping. Raw PNG/JSON,1:1pairs and4xnearestcrops inD evidence; backgrounds/time/focus vary, not pixel-equality benchmark. Normal hardware GUI/soak not run for typography-only task.
- All311protected,167Python includinggenerate.py,24JSON,providers/golden/native/preview/otherproject inputs unchanged. Tools/recipe/candidates D: only. Historical generate.py remains unchanged/unhinted recipe; currentD recipe hash/provenance inSOURCE with reproducible timestamp proof. NoDesktop/install replacement, installer/push/tag/release. PreviousmanualDemo was closed byUSER after failed backgroundmenuExit attempts; do not claimautomaticstop.

Full report [phase4-stage2d-google-sans-hinted.md](docs/migration/phase4-stage2d-google-sans-hinted.md). Evidence `D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/` (`comparison/`1x+4x,`candidate-comparison/`,`after/`,`test-receipt.json`,`native-publish-receipt.json`). Manual commands in report for synthetic `--demo-tray` and normal isolated `--profile-dir manual-live`. Exact next step: maintainer visual acceptance of this EXE; STOP before4.3, reuse completed builds/tests/captures.

## Stage 4.2c - Offline typography audit and physical-pixel text alignment (2026-12-05)

Stage 4.2b (including compensated grain 0.005 dark advanced-color / 0.02 light or SDR and diagnostics) is ACCEPTED. Stage 4.2c implementation and automated verification COMPLETE; exact candidate visual acceptance is pending. **STOP before Stage 4.3; no Python removal authorized.** This section supersedes older current-task/stop notes below.

- Bundled Google Sans 400/500 are static glyf instances fixed at opsz18, not named Google Sans Display; no fvar/Google Sans Text and no glyph/stem hints. Full offline metadata/provenance retained. No font/download/license/dependency change; no verified separate official OFL Text filename was invented.
- Flyout-only explicit real 400/500 weights, text layout rounding and bounded physical-origin/baseline correction in both themes. Parent-layout and DPI updates preserve the stationary surface and existing animation. Font sizes/colors/layout/material/noise/border/shadow/HICON unchanged. Menu stays Segoe UI Variable Text/Segoe UI in both EN/RU themes.
- Release: 0 errors / 0 warnings, 61.13s. Full serialized .NET: **3940 passed / 0 failed / 0 skipped**, 2m51s. TRX retains ALL3906 baseline cases +34 new. ALL28659 golden observations forward/reverse, 26500 individual+2159 grouped, 0 pending. Old tests/corpus unchanged.
- Clean NativeAOT with HALOBATTERY_HIDAPI_PATH UNSET: 0 errors/warnings/noIL2xxx/IL3xxx/noCoreCLR/clrjit. EXE `DC3052A7BAFC35EF83146F4A1FF6D6FFB2829767790F08D5636CC900D6717082`; default source/published DLL `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Core/Tray direct and Release/AOT transitive graphs WindowsAppSDK/UseWinUI-free. Release/publish fonts+notices exact SHA matches.
- Exact shipping-native synthetic Demo PID43812 captured8 lossless physical1:1 AFTER PNGs paired with8 BEFORE: EN/RU, light/dark, flyout/menu. Native UIAutomation selects language without cursor/key input. Actual125%: flyout450x309, menu225x293, gap15px=12DIP, frozen shell parameters unchanged; no observed clipping. Desktop backgrounds/time/focus differ, so no pixel-equality/perceptual-cure claim. Own Demo exited0; no permanent new GUI. Maintainer must judge remaining static-font jaggies on target monitor.
- All311 protected,167Python,24Wave2JSON,8native,providers/registry/golden/preview data unchanged. Of366shell only permittedBatteryDayWindow typography differs. One test-project Compile link shares the pure value policy; no package/reference/lock change. No Desktop/install replacement, installer, push, tag or release.

Full report [phase4-stage2c-typography.md](docs/migration/phase4-stage2c-typography.md). Evidence `D:/Ai/Codex/2026-12-05/halobattery-typography/`; `before/`, `after/`, `comparison/`, `font-audit/`. Manual command: `publish-final/HaloBattery.exe --demo-tray --verbose --profile-dir D:/Ai/Codex/2026-12-05/halobattery-typography/manual-profile`. Exact next step: maintainer visual acceptance; STOP before4.3. Reuse completed logs/captures, do not repeat builds/tests absent new source edits/evidence.

## Stage 4.2b - ACM/HDR noise and live GUI diagnostics (2026-12-05)

Stage 4.2a is visually ACCEPTED by the maintainer. Stage 4.2b implementation and automated verification COMPLETE; manual visual acceptance of this exact native candidate is pending. STOP before Stage 4.3; no Python removal authorized. This section supersedes older current-task/stop notes below.

- Own shared256px SDK noise was .02 (premultiplied A5/255). Preserve exact SDR asset/opacity/tiling/clip. Only positively identified ordinary SDR enables it; ACM/WCG/HDR, pending queries and native API errors set own opacity0. Existing DesktopAcrylicController, border/radius/shadow/animations remain unchanged.
- NativeAOT-safe per-window CCD helper queries AdvancedColorInfo2, with legacyInfo fallback, bounds/retries and source/target mapping. Existing UI DisplayInformation and ContentIslandEnvironment notifications refresh color/monitor changes; one background worker coalesces generations and disposal rejects stale replies. No display writes, recurring timer or await on opening.
- GUI WriteDiagnostics snapshots current UI/config/history/theme/notification/lifecycle data and immutable completed-poll protocol lines. Off-thread coalesced worker performs real HID enumeration only, reads last120log lines and atomically replaces diagnostics.txt. No false HID/Phase2 stub, repoll or OpenPath. DiagnosticsReport formatter and headless probe unchanged.
- Release0errors/0warnings37.48s; full.NET3894passed/0failed/0skipped87s, ALL3853baseline retained +41new (29noise/12diagnostics). ALL28659golden bothorders0pending. No old test/corpus change.
- CleanNativeAOT/default repositoryHIDAPI:0errors/0warnings/noIL2xxx/IL3xxx/noCoreCLR/clrjit. EXEC550D1A051372D4BC23F0CB489C4D75D6F8006F58CA35411AD87CEF03BD826D3;source/published/actuallyloadedDLL73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2. Headlessprobe exit0/1.48s/22HID/4statuses/0errors/headerHaloBatteryv2.0.0/noXAML/CoreCLR.
- Bounded shipping NativeAOT GUI, no service verification window: actualflyout/menu remain Acrylic, currentmonitorWCG detected and ownnoise0. Diagnostics command writes all requested sections with completed synthetic provider lines and real HID inventory, UIcommand returns in4.6ms. Eight additional open/close cycles; GDI332->332,USER148->151 (plateaucycles3-8). Kernelhandles1101->1211; this short test does not prove a long-term kernel-handle/COM-resource bound. Demo exits0. No claim of full-day soak or physical test of every display-mode toggle.
- All311protected,167Python,24Wave2JSON,98providerlogic/registry,native-hidapi,acceptedpreview and project/package files unchanged; of366shell files ONLY permittedShellSurfaceGrain changed. Core/Tray direct+Release/AOT graphs WindowsAppSDK/UseWinUI-free. No Desktop/install replacement, installer, push, tag or release.

Full report [phase4-stage2b-acm-diagnostics.md](docs/migration/phase4-stage2b-acm-diagnostics.md). Evidence D:/Ai/Codex/2026-12-05/halobattery-acm-diagnostics. Exact next step: maintainer runs publish-final/HaloBattery.exe with isolated manual-profile for ACM visual acceptance. Do not start Stage4.3 or repeat completed builds/tests/probes without new evidence.


## Stage 4.2 - Settings enlarged preview restored (2026-12-05)

Current narrow task COMPLETE; repeat the maintainer's visual check and STOP before Stage 4.3. Stage 4.2 as a whole is not signed off and no Python removal is authorized.

- Exact regression: the new synchronous direct bridge called ApplyPreview before request generation/pending ownership existed. The first reply was dropped, then pending latched. The bridge also discarded transition metadata, and the host supplied a static 16px image scaled to80 instead of the native80px source render.
- Restored pending/generation ownership, stale-reply rejection, original transition packet and a per-Settings disposable preview session. The original DevicePreview.cs is byte-identical to local v1.18.0 tag38fd57a3a793d623710ed6ca14b6405e2b8b1ea5:450ms TrimEnd cubic(.16,1)/(.3,1),300ms Color cubic(.25,.1)/(.25,1), interruptible StartingValue. No layout/material/font/color/spacing/flyout/menu/HICON redesign.
- Additive Core80px renderer uses source-derived native geometry/font/glyph masks, exact Pillow BOX/compositing, current90-frame/3second charge state, mono/color/mixed verified custom masters, Classic and brands. Existing Core renderer/HICON/resources remain unchanged. Bounded4art/2frame cache plus4verified selected masters; window close disposes the session. Strict historical asset validation copies208existing non-Python catalog data files (16,748,029bytes) in UI output; streams only selected metadata, no global catalog retained in RAM.
- Release0errors/0warnings35.51s; full.NET3853passed/0failed/0skipped85s, ALL3826baseline preserved +27new cases. Exact source pixel hashes include11frame/background references and32custom combinations. ALL28659golden bothorders0pending. JIT-only bounded GUI:179checksPASS in3processes, all exited; actual direct callback, initial/rapid selection, held stale decodes, charging updates, DPI geometry, page disposal/re-entry. After30switches GDI54->54, USER66->62. This is not a full-day RAM/soak or shipping NativeAOT visual acceptance.
- CleanNativeAOT/default repositoryHIDAPI:0errors/0warnings/noIL2xxx/IL3xxx/noCoreCLR/clrjit. EXE666CBFBB8E2DFF244CE6675562F0E032C45C82B6391239877C9359162F39CDB0;source/published/actuallyloadedDLL73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2. Headlessprobeexit0/1.59s/16HID/3statuses/0errors,HeaderHaloBatteryv2.0.0,noXAML/CoreCLR.
- Core/Tray remain WindowsAppSDK/UseWinUI-free directly/transitively. All167Python/24JSON/native-hidapi/version/provider/golden/oldtests untouched. Six old implementation/harness files contain only preview-related changes; originalcontrol/oldpreviewtests/otherprotectedvisuals preserved. No Desktop/install replacement, registry cleanup, push or permanent GUI. User manually exited oldD:copy; bounded tests used synthetic profiles and no hardware.

Full report [phase4-settings-preview.md](docs/migration/phase4-settings-preview.md). Evidence D:/Ai/Codex/2026-12-05/halobattery-settings-preview. Exact next step: user runs publish-final/HaloBattery.exe with isolated manual-profile for visual preview/animation approval. Do not start Stage4.3 or repeat completed builds/tests/probes without new evidence.


## Completed - Phase 4 Stage 4.1 (2026-12-05)

This is the current state and supersedes older stop instructions below. **Stage 4.1 COMPLETE; STOP before Stage 4.2 (manual GUI/soak).** Phase 3 remains accepted: 115/115 modules, 98/98 concrete providers and 28,659/28,659 golden observations.

- Canonical C# version is 2.0.0 in Directory.Build.props, generated ApplicationVersion.Current and both CLI/tray runtime diagnostics; FileVersion/AssemblyVersion are 2.0.0.0. About and menu contain only two matching version-literal substitutions in ONE of 366 shell files. Exact byte reversal proves every other byte unchanged; all 311 protected files are unchanged.
- Default native input is repository native/hidapi/bin/win-x64/hidapi.dll, 535,040 bytes, SHA-256 73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2. Build/source/output/publish hashes are mandatory; explicit HALOBATTERY_HIDAPI_PATH requires the same hash. Clean NativeAOT used no override or historical temporary folder. Global D:/Dev DLL unchanged. Fixed-artifact binding is reproducible; bit-exact compiler rebuild is explicitly not proven.
- Release: 0 errors / 0 warnings, 19.92 seconds. Full serialized .NET: 3,826 passed / 0 failed / 0 skipped, 96 seconds; all 3,806 baseline cases retained plus 15 profile and 5 version/native-binding cases. All 28,659 golden observations passed in both orders, 0 pending. Existing offline build-script tests: 20/0/0; five additional canonical-version mock cases: 5/0/0. No old test or corpus changes.
- NativeAOT: exit 0, 0 errors / 0 warnings, no IL2xxx/IL3xxx or CoreCLR/clrjit payload. Core/Tray direct and Release/AOT transitive graphs contain no WindowsAppSDK/UseWinUI. EXE SHA-256 8CE9DAA3D9E8C4BE25F25FF05FB5A9DBEE7650485A8D3821CE51546CD436420B. Canonical, published and actually loaded HIDAPI all match the required hash.
- Final headless probe: exit 0, 2.10 seconds, 24 HID interfaces, 6 statuses, 0 errors, no XAML/CoreCLR. Header Halo Battery v2.0.0. Actual readings: WLmouse Beast X Max 57%, 1MORE HQ60 100%, Flow100@Lofree 90%, Xbox One Game Controller 100%, G502 X PLUS 79% (all online, not charging). Fresh WGI 3537:105E remain=1000/full=1000; final xinput:0 is NOT coarse. S24+ 91% is offline OS-retained data with charging unknown. First final-candidate probe lacked an active controller; after the maintainer woke it, ONLY the identical probe was repeated. Both receipts are preserved.
- Synthetic 1.18 fixtures preserve all 22 defaults, seven device maps, history/ETA, durable notification settings and unknown fields. No normal valid field incompatibility found. Existing limits are documented: whitespace-only name presentation, extra BOM tolerance, and persisted low_sound without a C# playback consumer. No real profile touched.
- Readiness audit records 310 conditional external Python consumers, 49 C# dependency callsites, four actual TODO(v2-behavior) markers, a separate unmarked WGI conversion-catch gap and 425 packaging/notices inputs. Safe Python detachment belongs to 4.3; packaging/signing/installer verification belongs to 4.4. No behavior gap was changed here.
- A final recursive search caught one additional version placeholder in TrayApplication.WriteDiagnostics (outside 366/311). Only its Version value now uses the common constant; the new version test gained assertions. Full final build/tests/AOT/probe were repeated for that exact candidate; old successful evidence remains in attempts/runtime-version-scan.
- All 167 Python files, 24 Wave 2 definitions, all provider logic/registry and prior tests remain unchanged. No GUI/soak, Desktop/install replacement, registry cleanup, C: installation, installer, push, tag or release. The user manually exited the older D: copy; the agent terminated no application.

Full report: [phase4-stage1-integration.md](docs/migration/phase4-stage1-integration.md). Readiness lists: [phase4-readiness-audit.md](docs/migration/phase4-readiness-audit.md) and its JSON. Evidence: D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1. Exact next action: await Stage 4.2 authorization; do not repeat completed builds/tests/probes or resume old tasks.


## Completed - focused WGI / GameSir 3537:105E diagnostic fix (2026-12-05)

Phase3 remains accepted:115/115 modules,98/98 concrete providers,28659/28659 golden. **STOP before Phase4.** Only2Corefiles changed plus1newtestfile and documentation. No visual/shell/HICON/Settings/Iconify, protocol/policy, cache/COM/native call, csproj/package, Desktop/install, registry or Git publication changes.

- Exact cause: NativeAOT WAS selecting WGI, but in-process structured reports bypassed legacy Parse's `[WGI]` diagnostic rendering. Baseline xinput:0 literalXboxOneGameController/emptyApprox/emptyUiMessage/IsCoarsefalse provesvalidWGIbranch. Added typed raw-report/empty-list rendering and ONEControllerProvidernormalDiagnostics.AddRange after0slotreturn; Errors/ReadErrors unchanged. Two original files exactly reconstructable by removing only additions;608otherproduction/907oldtestinputs unchanged.
- Source policy unchanged: vendorHID>singleeligibleWGI>XInputcoarse; no orderedmulti-slotpairing; finalkey/source ALWAYSxinput:0/xinput.105E has noGameSirHIDmodelentry and keeps WGI1000/1000; only1098specificplaceholderrejects. RawXboxOneGameController intentionallynotGenericNames. Existing30x100ms+300ms discovery/8s cache unchanged; no speculative apartment/subscription rewrite.
- Release0errors/0warnings12.59s; full.NET3806passed/0failed/0skipped149s,all3791baseline retained+15new,ALL28659goldenbothorders0pending. Oldtests/corpus/366shell/311protected/167Python/6native/24JSON/existingprojects/shared/priorprovidersSHAfrozen. Core/Traydirect+Release/AOTgraphs AppSDK/UseWinUI-free.
- NativeAOTexit0/0errors/0warnings/noIL2xxx/IL3xxx/noCoreCLR/clrjitpayload. EXE SHA256 `FF62B63527B0472F0712C3F08E68C4D42563212E67E63CDE0A234BD03B6552A0`; mandatory source/copied/actuallyloaded patched hidapi.dll `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Explicit HALOBATTERY_HIDAPI_PATH used.
- Final actualprobe exit0/1.80s/23HID/4statuses/0errors/noXAML/CoreCLR/clrjit. `[WGI] 'Xbox One Game Controller' 3537:105e status=Discharging remain=1000 full=1000 rate=None -> 100%`; `[XInput] slot 0: type=2 grade=3 -> 100`. Devices xinput:0 Level100/Approxempty/IsCoarsefalse,online/notcharging. Otheractual:Beast57/Flow91,online/notcharging;S24+82offline/unknowncharging(OScache).
- FirstprobehadUSBparentbutnoXInputslot/HIDchild; preserved separately. Userwokepad,thenONLYunchangedprobe repeated; no rebuild/test repeat. Agent stopped/killed/restarted noapp, no Desktop/install replacement, newcandidateheadlessonlyanditexited. One new-test target-typednew compile correction has archived log/exactreverse/independentreview; no oracle/assertion changes.

Report [wgi-gamesir-native-aot-audit.md](docs/migration/wgi-gamesir-native-aot-audit.md). Evidence `D:/Ai/Codex/2026-12-05/halobattery-wgi-gamesir`; actual native-probe.json + native-probe-receipt.json + wgi-live-regression-receipt.json and EXE linked in report. **COMPLETE; await maintainer before Phase4.**

## Completed - Phase 3 / Wave 3 Megabatch 4 of 4 (2026-12-05)

Authority: maintainer attachment `dd8d264a-f8dd-4b44-978e-0ac5c75d7915/Pasted text.txt`. This current completion supersedes older stop entries below, which remain historical evidence. **Phase3 (Waves1/2/3) COMPLETE; STOP before Phase4.** No Desktop/installed replacement, registry cleanup, push/PR/release, UI/version/installer change or Python removal.

- Seven remaining modules ported: Endgame4kProtocol459(helper, not registered), Endgame4k36(ordinary release-held), EndgameWE647, Finalmouse105, Eweadn28, EweadnYdx116, Ajazz179. New1570 golden; **28659/28659(100.00%) forward/reverse, 0pending;115/115modules**. Complete26500standalone+2159grouped. Existing CompX/activity helpers counted once and unchanged.
- Sequential gate4A: Release0errors/0warnings31.40s;3635passed/0failed/0skipped2m22s,all3466baseline retained,+167units+2goldenorders;28336golden. Gate4B ONLYafter4APASS: finalRelease0/0,11.99s;3791passed/0failed/0skipped1m23s,+154units+2goldenorders,all3466baseline+3635prior-stage cases retained by exact TRX multiset/outcome comparisons. Serialized original runsettings; no filters/skips/assertion weakening.
- Full Registry ALL98source classes/instances, exact import order and allName values,95distinctnames; six concrete admissions, helperunregistered. Independent AST31+51PASS. Release-heldEndgame4K/Kysona and all prior held policies preserved. Actual AJ159402D remains enabled, matching source. Explicit acknowledged source-test diagnostic policy is separate from ordinary Poll/--probe; no environment activation.
- Source corrections to old matrix: WE stateless/noCompX/battery-before-link; A1 no checksum or freshness echo; EweadnD1proseonly and unused300sconstant means indefinite source cache. Strong finally cleanup/cancel rollback; frozen raw signed-native pattern reused. Only known native implementation's missing caps gets the accepted read-only supplement; rejected injected metadata never falls back.
- FreezePASS366shell/311protected/167Python/6native-hidapi/24Wave2JSON, Generic engine, all existingcsproj, BluetoothMTA, CompX, activitygate/listener/hub and all previous providers. Of603oldproduction ONLYRegistry changed;7newfiles->610production. Four old test files ONLY explicit admission expectations, exact reverse proofs; all4Afiles unchanged. No new package/C: installation/defaultD:/Dev DLL edit. Core/Tray direct+Release/AOT graphs remain AppSDK/UseWinUI-free.
- One final NativeAOT publish exit0/0errors/0warnings/noIL2xxx/IL3xxx/noCoreCLR/clrjitpayload. EXE SHA256 `580971E7D7253D9C11E4714C734CB3858619882A87A13F256096FBBD7ACFB416`. Source/copied/ACTUALLYLOADED patched hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`; mandatory explicitHALOBATTERY_HIDAPI_PATH used for publish/probe.
- Actual single headlessprobe exit0/1.90s/23HID/0errors,validJSON,16module snapshots,noXAML/windows/CoreCLR/clrjit. BeastXMax57%,Flow10091%,Xbox100%,online/notcharging. S24+73% Online=true/Charging=true fromPhoneLinkcompanioncache; measurementtimeunverified. All new targetVIDsabsent: seven new protocols NOTphysically verified. Existing Razer/Logitech receivers present but noaccepted headset/G502battery. No prior readings relabelled.
- User manually closed Desktop beforeprobe; agent stopped/killed no app and replaced no installed/Desktop file. Newcandidate ran ONLYheadless, exited0; no newGUI/soak. Earlier4Bfailedcompile/test attempts retained. Final corrections ONLY2ulong literals,1missingusing,4newunit response-ownerIDs; exact reverse proofs/independentreviews preserve original maps/oracles/assertions.

Full report [phase3-wave3-megabatch4.md](docs/migration/phase3-wave3-megabatch4.md). Evidence `D:/Ai/Codex/2026-12-05/halobattery-wave3-megabatch4`; direct actual `native-probe.json`/`native-probe-receipt.json` and executable links in report. **Required work COMPLETE. Exact next action STOP before Phase4; do not repeat completed builds/probes or resume old tasks.**

## Completed - Phase 3 Wave 3 Megabatch 3 of 4 (2026-12-05)

Authority: maintainer attachment `86100e52-525b-4a05-a8dd-fa9af3b61c29/Pasted text.txt`. ONLY eleven named modules ported in sequential gated 3A/3B/3C. **STOP before Megabatch 4 and Phase 4.** No Desktop/installed replacement, registry cleanup, push, PR update or release.

- Stage 3A: Release 12.25s, 0 errors/0 warnings; 3160 passed/0 failed/0 skipped, 114s; +685 golden. Stage 3B: Release 27.60s, 0/0; 3303 passed/0/0, 74s; +341 golden. Stage 3C/final Release: 15.66s, 0/0; 3466 passed/0/0, 80s; +68 golden. TRX name/outcome multisets retain ALL 2948 baseline and every prior-stage case. Added 518 cases =512 units +6 cumulative golden-order cases.
- Golden: 1094 new (917 individual +177 grouped), aggregate 27089/28659 (94.52%) forward/reverse; 25009 individual +2080 grouped. 1570 later observations pending, NOT skipped tests. CompX724, atk_activity61 and atk_bitmouse47 counted once. Migration matrix 108/115 modules.
- Source-faithful registry has 92 instances/89 distinct names, rather than the task's 91: lamzu.py defines TWO separately instantiated classes, both Name=lamzu. All twelve new instances preserve Python import order. Akko S9 and Moondrop are headsets; MSI also includes STRIKE PRO keyboard. None of Stage 3B uses activity/BitMouse/CompX; no invented helper or input listener added.
- Lamzu SW/Tachi ordinary Poll and headless probe remain unconditionally release-held: no enumeration/open, no environment opt-in. The explicit acknowledged experimental API is separate. Every CompX consumer owns its instance; CompXProtocol is byte-identical and needs no additive method. Local raw signed-result sessions reuse the accepted frozen HyperX factory; typed cache unwrapping never silently replaces an injected backend. New metadata helper uses only the existing read-only caps adapter.
- Source table/state/wire audits cover all eleven modules; independent AST checks 25+34+27 PASS. Expected/transcripts are comparison-only; source inputs construct fixtures. Original mapping SHA values remain unchanged; supplementary exact reverse proofs document exporter helper-return dedup, report-argument alias and exact source clocks. Typed malformed read projections retain source retry/cardinality, including source float-hexdump TypeError.
- MSI owns ONLY VID0DB0. Actual NativeAOT probe inventory contains 1462:7D97 MYSTIC LIGHT and produces NO msi reading; injected foreign-VID/known-PID tests reject before caps/open. Defensive VID guard validates the native enumeration contract. TODO(v2-behavior): source legacy MSI 15-byte 00/0F/20 reply still raises typed IndexOutOfRangeException, matching Python IndexError; unit tests prove handle cleanup, cache rollback and coordinator isolation. Do not silently harden this source behavior without maintainer decision.
- Freeze PASS: 366 shell/311 protected/167 Python/6 native-hidapi/24 Wave2 JSON, Generic engine, all existing csproj, Bluetooth MTA, CompX and keyboard gate/listener/hub plus every prior provider. Of 590 old production inputs ONLY ProviderRegistry changed; 13 new files bring compiled inputs to 603. Five old test files contain ONLY explicit admission expectation updates, with exact reverse reconstruction; no assertion removed, filter or skip. No new packages, C: installation or default D:/Dev DLL edit.
- Final NativeAOT ONCE: exit0, 0 errors/0 warnings, no IL2xxx/IL3xxx or CoreCLR/clrjit payload. Core/Tray direct and Release/AOT graphs remain WindowsAppSDK/UseWinUI-free. EXE SHA256 `0AE3B320D352F817541511D437DCCEEC6B352F2D7511ED9B4AF41625C803195F`; copied AND actually loaded hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Mandatory accepted HALOBATTERY_HIDAPI_PATH used for publish/probe; loaded DLL is this publish folder's copy.
- Actual single headless probe: exit0, 3.03s, 23 HID interfaces, valid JSON, 0 errors, 23 module snapshots, no XAML/windows/CoreCLR/clrjit. Actual WLmouse Beast X Max59%, Flow100@Lofree92%, Xbox One Game Controller100%, all online/not charging. S24+38% is OFFLINE with charging unknown, an OS-retained value, NOT a live connected-phone claim. All eleven new target VIDs absent, so their wire protocols are NOT physically verified; no earlier levels reused. New candidate never ran GUI/soak.
- No HaloBattery app was running before the final probe; fresh exclusive check confirmed absence. Agent stopped/restarted NO app and replaced no Desktop/installed file. Initial failed 3A fixtures (3157/3/0 then3158/2/0) and 3C admission expectation (3465/1/0) are preserved with logs/TRX and minimal reverse correction proofs. All production files stayed unchanged after their successful staged freeze.

Evidence `D:/Ai/Codex/2026-12-05/halobattery-wave3-megabatch3/`. Full report [phase3-wave3-megabatch3.md](docs/migration/phase3-wave3-megabatch3.md). Required work COMPLETE. Exact next action STOP and await maintainer before Megabatch4; do not repeat builds/tests/probe or older tasks automatically.


## Completed - Phase 3 Wave 3 Megabatch 2 of 4 (2026-12-05)

Authority: maintainer attachment `53ab2de3-3189-40ff-8c11-917570a7b5db/Pasted text.txt`. ONLY eleven named providers ported in sequential gated2A/2B/2C. **STOP before Megabatch3/4 and Phase4.** No Desktop/installed replacement, registry cleanup, push, PR update or release.

- Stage2A Audeze/Fractal/JBL/Jabra: Release18.58s,0errors/0warnings;2650passed/0failed/0skipped53s,+234golden. Stage2B SonyH9II/SonyInzone/Plantronics/Skullcandy: Release10.36s0/0;2762passed/0/0,55s,+344golden. Stage2C DJI/SHIELD/Steam: Release23.92s0/0;2948passed/0/0,65s,+357golden. All2557baseline and all prior-stage cases preserved by TRX multiset/outcome comparisons. New391=332units+6golden-order cases+53supplemental source cases.
- Golden935new,25995/28659(90.70%) bothorders;2664later observations pending, NOT skipped tests. New811individual+124grouped;total24092individual+1903grouped. CompX724/activity61 counted once. Migration matrix97/115. Registry80instances/78distinct source names (three independent JBL modules retain Name=jbl), exact Python relative order. No shared coordinator change needed; owner indices isolate them.
- Protocol/source audits cover every ordered VID/PID/model/command table. Expected/transcripts are comparison-only; source inputs construct fixtures. Native-only type projections and exporter omissions are explicit. Source failed-open Steam wrapperclose (no acquired native handle) is assertion-only projection, with strict acquired-handle cleanup preserved. Every source mapping original SHA retained; small corrected-new-fixture/compiler/admission deltas have independent exact reverse proofs.
- Local adapters: Audeze reuses frozen same-handle TurtleBeach control-input capability; Skullcandy wraps frozen HyperX raw control/interrupt session for fresh-IRQ or changed-known-snapshot checks. Sony-local SetupAPI/SerialPort supports H9 serial and H5 HID independently; native COM guard ALWAYS rejects held H9II0FA8. Dedicated H9II HID0FA8 is enabled. DJI-local WinUSB/SetupAPI selects existing2CA3:4011/MI06, validates IF6 FF/F0 and bulkIN86, exposes only read4096/1000ms, no commands/driver installation. Existing WinUSB binding required; libusbK backend not introduced.
- Passive JBL/DJI scoped Poll joins/closes workers before return; Watch owns persistent workers and cancellation releases them. DJI transaction ownership guards prevent a canceled snapshot accessor from retiring Watch's reader; cancel stops producer synchronously and rollback occurs after join. Steam uses one shared bounded5s listen,0.4s quietwindow,16slots/4096reports, passive only; lifetime ambiguous aliases remain retired.
- SHIELD rereads board identity each poll, USB wins BT, unknown charger preserved. Provider-local PythonUnicode16 lower helper fixes fallback identities without changing frozen casefold helper;1,114,112scalar+2,228,224context table-model checks and11actual C# unit cases pass. Plantronics incomplete native prefixes are refused safely instead of Python IndexError; explicit TODO(v2-behavior), valid frames and63frozen observations unchanged.
- FreezePASS:366shell/311protected/167Python/6native-hidapi/24Wave2JSON, Generic engine,all existingcsproj,BluetoothMTA,CompX,KeyboardActivityGate/Win32KeyboardActivityListener/SharedKeyboardActivityHub and every prior provider. Of571prior production inputs ONLY ProviderRegistry changed;19new files bring compiled inputs to590. Four old test files differ ONLY by expanded admission arrays/count, proven by reverse byte-exact reconstruction. No new packages, C: installation or defaultD:/Dev DLL edit.
- FinalNativeAOT ONCE:exit0,0errors/0warnings, noIL2xxx/IL3xxx orCoreCLR/clrjit payload. Core/Tray direct+Release/AOT graphs WindowsAppSDK/UseWinUI-free. EXE SHA256 `0DFBA348F74DB5584E02CF7E3A047974817918BFA4130E193FACFD6DA9557306`;copiedhidapi.dll `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Explicit accepted patched HALOBATTERY_HIDAPI_PATH used;source/copied DLL exactmatch.
- Actualsingle headlessprobe:exit0,4.23s,22HID interfaces,validJSON,0errors,36module snapshots,noXAML/noCoreCLR/clrjit. ActualFlow100@Lofree94%,online/notcharging,Sourcebluetooth;S24+5%,OFFLINE/chargingunknown,Sourcephone_link (OS-retained value, not a live connected-phone claim). New eleven target protocols NOT physically verified; no earlier readings reused. New candidate never ran GUI/soak.
- User chose MANUAL closure of stableDesktop1.18 instead of stopping the historical D: app. Agent observed no running app beforeprobe, terminated NO app, then restored exactly the SAME DesktopEXE SHA `6EFECDC71E7EA1C43AF5B65E2912CC630C0F110D6E712E01F4FFB608B42CEE37`,PID34664,alive. Desktop/installed FILES not replaced. Full-run xUnit collections serialized without filters/skips/assertion changes: two unchanged old USER-counter lower-bound decreases were retained; exact releasing owner remains unproven, not a claimed renderer leak fix.

Evidence `D:/Ai/Codex/2026-12-04/halobattery-wave3-megabatch2/`. Full report [phase3-wave3-megabatch2.md](docs/migration/phase3-wave3-megabatch2.md). All required work COMPLETE. Exact next action STOP and await maintainer before Megabatch3; do not repeat builds/tests/probe or older tasks automatically.

## Completed - Phase 3 Wave 3 Megabatch 1 of 4 (2026-12-04)

Authority: attachment `8877dd2e-1e83-4fc8-9bca-052aa0c3dc53/Pasted text.txt`. Only the twelve named providers were ported in sequential stages 1A/1B/1C. All required checks COMPLETE. **STOP before Megabatch 2, mouse batches and Phase 4.** No Desktop/installed replacement, push, PR update, release or tray registry cleanup.

- Stage 1A: Keychron, Cherry, Lofree, Monsgeek, Royuan; +481 golden, 2384 tests passed. Stage 1B: Aula F108, AttackShark X66, ATK Keyboard; +415 golden, 2472 tests passed. Stage 1C: Dareu, Inphic, iRocks, Rapoo; +731 golden, 2557 tests passed. Each stage Release build and full tests passed before starting the next. Only one final NativeAOT publish.
- Final Release: 0 errors / 0 warnings, 9.81s. Full .NET: 2557 passed / 0 failed / 0 skipped, 30s. All 2268 original cases and all prior-stage cases retained by independent TRX multiset/outcome comparisons. New 289 =283 unit cases +6 cumulative golden-order cases. No tests removed, skipped or weakened.
- Golden: 1627 new, aggregate 25060/28659 (87.44%) forward/reverse; 3599 later observations pending (not skipped tests). New 1273 individual +354 grouped; overall 23281 individual +1779 grouped. CompX724 and atk_activity61 counted once. Migration matrix: 86/115 modules, including the already ported static-registry helper. Exact twelve-module table in report.
- Independent root AST audits match ordered VID/PID/model/alias tables across all twelve source modules. Python source/test/corpus remain immutable; Expected/transcripts are assertion-only. Source helper-return list metadata and rejected real-clock/logging/Mock/lambda/type boundaries are documented. Initial new-fixture mismatches were corrected from source inputs with byte proofs; strict cardinality/wire/status assertions remained unchanged. All production files stayed identical after each initial stage build.
- Shared Raw Input: new injectable SharedKeyboardActivityHub gives independent generation-bound leases over one lazy process native owner. The ONLY old activity-code change replaces KeyboardActivityGate's default listener expression; explicit injected listeners and all gate timing/path/hold logic are unchanged. Exact reverse replacement reproduces original bytes/SHA. Frozen Win32 listener and MchoseK99 protocol/timings are unchanged. Closing/cancelling one lease keeps the other alive; last release retires native owner without callback joins/deadlocks. Both actual Windows OS coexistence tests (including MchoseK99+Atk Watch on one HWND) pass with all old OS tests retained.
- Every new CompX consumer owns its instance. Dareu/iRocks source uses only framing/checksum, no report-caps queries; none were invented. CompXProtocol is byte-identical to baseline, no additive API needed. Inphic/Rapoo remain passive-only, with their different source candidate dedup/quiet/retention policies.
- Registry: 69 instances /68 distinct names in exact Python relative order. Only old production changes: twelve explicit Registry admissions and proven one-expression Gate default. Twelve new providers plus two local helpers bring compiled inputs from557 to571. Four old test files contain admission-expectation changes only.
- Freeze PASS: 366 shell,311 protected,167 Python,6 native/hidapi,24 Wave2 JSON,Generic engine,four existing csproj,Bluetooth MTA,CompX and all unaffected providers unchanged. Core/Tray direct and Release/AOT graphs contain no WindowsAppSDK/UseWinUI. No new dependency/toolchain/C: installation/default D:/Dev DLL edit.
- NativeAOT: exit0,0 errors/0 warnings including no IL2xxx/IL3xxx; no CoreCLR/clrjit payload. EXE SHA256 `9B6308010196CC5E56090A531A478C291C1E93204B0A5C05E417ED253AB9F055`; hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Final publish/probe explicitly use accepted patched HALOBATTERY_HIDAPI_PATH; copied DLL exact match.
- Final live probe after maintainer woke Flow100: exit0,4.21s,22HID interfaces,validJSON,0errors,noXAML/noCoreCLR/clrjit. Actual reading ONLY Flow100@Lofree 95%,online/not charging,Source=bluetooth,exactly one record. Six 05AC:024F HID descriptors all identify Flow100; no Lofree/AulaF108 result. Physical Bluetooth no-duplication PASS. Other target VIDs absent; new twelve protocols are not physically verified.
- First successful final probe had Flow100 absent (4.48s/16HID/0readings); raw evidence retained in probe-before-flow-wake. Maintainer explicitly woke keyboard, so only the unchanged hardware snapshot was repeated; no build/test/AOT repeated. Exclusive probes intentionally stopped only the exact old owned D:test runtime after identity checks, then restored the SAME unchanged F0D38 executable/manual-profile, final PID46820. New candidate headless only, no GUI/soak. Desktop/installed copies untouched.

Evidence `D:/Ai/Codex/2026-12-04/halobattery-wave3-megabatch1/`. Full report [phase3-wave3-megabatch1.md](docs/migration/phase3-wave3-megabatch1.md). Exact next step: STOP and await maintainer before Megabatch 2. Final source/runtime postcheck receipt records exact candidate hashes and restored process identity.

## Historical completed - Phase 3 Wave 3 Small Batch 2 of 13: HyperX (2026-12-04)

Authority: attachment `fc8dfe6c-b622-49d8-8abe-fdf798eb1990/Pasted text.txt`. Only HyperXProvider, HyperXCloud3Provider, HyperXCloud3SProvider and HyperXCloudCoreProvider were ported, with one new provider-local native session helper. Required checks COMPLETE. **STOP before keyboard_transactions (Small Batch 3), other batches and Phase 4.** No Desktop/installed replacement, push, PR update, release or tray registry cleanup.

- Cloud II preserves exact HP 52-byte and Kingston 62-byte dialects, strict endpoint selection, real same-handle GET_INPUT_REPORT6/62 prepare and separate battery/charge queries. Failed prepare is ignored as in source; it is never replaced with a feature read.
- Cloud III preserves source 62-byte output, six read attempts, both reply IDs, and feature fallback ONLY for `incorrect function` / `0x00000001` after a negative write or matching exception. Its alternate0FCC receiver retains separate identity. Cloud III S is output-only, reads all collections, remembers a successful output path and retries a refused cached path again in the full fallback loop. No invented feature fallback or interface3-only filter.
- Cloud Core uses source 64-byte feature request, short monotonic 250ms window, exact 20-point CloudFlight floor curve and persistent last 20 voltage history. Every valid sample updates history before first-or-charging cable/dongle merge; unknown charging remains explicitly unknown. Cancellation/escaping failures roll back history/output paths; every handle closes and late results are rejected.
- New local HyperXNativeSession preserves raw signed native write/error semantics and GET_INPUT_REPORT on the SAME owned handle. Typed UnsafeAccessor reuses the actual original IHidApi, as the accepted TurtleBeach pattern; injected/opaque backends never silently become real hardware. No reflection, frozen transport/native/csproj edit.
- Registry: 57 instances/56 distinct names, four explicit admissions in exact Python relative order. Old production change ONLY Registry; all 552 earlier inputs otherwise unchanged, five new files bring compiled manifest to 557. Four old test files contain admission-expectation changes only.
- Release:0 errors/0 warnings,19.30s. Full .NET: 2268 passed/0 failed/0 skipped,47s. All 2151 baseline TRX cases retained +115 units +2 cumulative golden-order tests. Initial run also passed all 2268 but had one CS0649 fixture warning; explicit `Silent=false` preserves default behavior without suppressing a warning or changing an oracle/assertion. Initial logs/TRX and one-line correction proof retained. Final full run clean.
- Golden: 76 hyperx +97 cloud3 +140 cloud3s +14 cloud_core =327 new, all forward/reverse. Aggregate 23433/28659(81.76%); prior 23106 retained, CompX 724 counted once. New 274 individual+53 grouped,39 named poll contexts/54 actual fixture poll calls; overall 22008 individual+1425 grouped,5226 later observations pending (not skipped tests). Expected/transcripts assertion-only. Omitted control GET/error/lambda events and rejected timeout/real-monotonic outer polls are explicit exporter boundaries, not fabricated oracles.
- Freeze PASS: 366 shell/311 protected/167 Python/6 native,24 Wave2JSON,CompXProtocol,Generic engine,four existing csproj,Bluetooth MTA,activity helper/listener and prior providers unchanged. Core/Tray direct+Release/AOT graphs WindowsAppSDK/UseWinUI-free. No packages/toolchain/C: installation/default D:/Dev DLL edit.
- NativeAOT: exit0,0 errors/0 warnings,no IL2xxx/IL3xxx or CoreCLR/clrjit payload. EXE SHA256 `5E84EA06E84460C6638F944A4732A2306E7B0F04E8C8FFFBFCC0540174CF767D`; hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitly use accepted patched HALOBATTERY_HIDAPI_PATH; copied DLL exact match.
- Actual new headless probe:exit0,3.39s,24HID interfaces,validJSON,0errors,noXAML/noCoreCLR/clrjit. Actual readings: WLmouse Beast X Max 61% (online=True, charging=False); Flow100@Lofree 96% (online=True, charging=False); Xbox One Game Controller 100% (online=True, charging=False); G502 X PLUS 79% (online=True, charging=False). Both new target VIDs 03F0/0951 were absent; physical HyperX exchanges are NOT verified. No old levels reused. New candidate headless only; GUI/soak not run.
- Exclusive probe intentionally stopped only the exact old owned D:test runtime after path/hash/DLL/command checks, then restored the SAME unchanged F0D38 executable/manual-profile, PID56712. Intentional forced stop is not a spontaneous crash/natural exit0. Desktop/installed copies untouched.

Evidence `D:/Ai/Codex/2026-12-04/halobattery-wave3-hyperx-batch2/`. Full report [phase3-wave3-hyperx-batch2.md](docs/migration/phase3-wave3-hyperx-batch2.md). Exact next step: STOP and await maintainer before keyboard_transactions / Small Batch 3. Final postcheck receipt records exact compiled hashes and restored process identity.

## Historical completed - Phase 3 Wave 3 Small Batch 1 of 13: CompX consumers (2026-12-04)

Authority: attachment `f5946079-e8b1-4e0f-a1e2-cec99cbb30d8/Pasted text.txt`. Only Areson, Fantech and AttackShark R11 were ported. All required checks are complete. **STOP before HyperX (Small Batch 2), other small batches and Phase 4.** No Desktop/installed replacement, push, PR update, release or tray registry cleanup.

- Three new providers follow the immutable Python sources. Areson preserves FA07/FA08, strict FA7B/FA7C exclusion, split command/reply collections and reply-first open/command-first close. Fantech preserves shifted layouts, checksummed-reply preference, first unchecked input before feature fallback, and Redragon tenths. R11 preserves precharge baseline, unplug reset, `<=300s` silent retention and strictly `>330s` fresh-session reset. No guessed wire commands or new fallback.
- Each consumer owns its own CompXProtocol instance/cache. Handles close in finally and escaping failures/cancellation restore state, including late cancellation. Known native `-1` semantics are normalized locally; raw injected IOException retains source behavior. Absent cfgmgr32 VID invokes no HIDAPI/caps calls.
- The ONLY shared-helper addition is read-only `QueryReportLengths`, needed because frozen HidDeviceInfo lacks Input/Feature lengths used by Areson/Fantech. Removing exactly that added method reproduces the previous CompXProtocol bytes/SHA. Old behavior and all 724 CompX observations remain unchanged and counted once. No shared transport/csproj edit.
- Registry: 53 instances / 52 distinct names, three explicit admissions in Python relative order. Four old test files contain admission-expectation changes only. All 549 prior production inputs are unchanged except permitted Registry and additive CompX; three new files bring the compiled manifest to 552.
- Release: 0 errors / 0 warnings, 21.99s. Full .NET: 2151 passed / 0 failed / 0 skipped, 23s. Independent TRX multiset/outcome check retains ALL 2047 baseline cases + 102 unit cases + 2 golden-order cases. First complete build/test run passed; no tests deleted, skipped or weakened.
- Golden: Areson 8 + Fantech 21 + R11 28 = 57 new, all forward/reverse. Aggregate 23106/28659 (80.62%); all prior 23049 retained. New 10 individual + 47 grouped observations, 20 named source contexts. Overall 21734 individual + 1372 grouped; 5553 later observations pending, not skipped tests. Expected/transcripts remain assertion-only; source literals supply inputs. Frozen export omissions (report caps, source closure frame and real-clock outer polls) are documented, not reconstructed from expected outputs.
- Freeze PASS: 366 shell, 311 protected, 167 Python, 6 native/hidapi, 24 Wave2 JSON, Generic engine, four existing csproj, keyboard activity gate/listener and prior providers. Core/Tray direct and Release/AOT transitive graphs contain no WindowsAppSDK/UseWinUI. No packages/toolchain/C: installation/default D:/Dev DLL edit.
- NativeAOT: exit 0, 0 errors / 0 warnings including no IL2xxx/IL3xxx; no CoreCLR/clrjit payload. EXE SHA256 `6FD585E9406F73F7FEE163FB75774EFDC20262033EFC7779291A39D807830A8C`; hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitly set accepted HALOBATTERY_HIDAPI_PATH; copied DLL matches the accepted patch exactly.
- Actual new headless probe: exit 0 in 2.11s, valid JSON, 23 HID interfaces, 0 errors, no XAML windows/modules and no CoreCLR/clrjit loaded. Actual readings: WLmouse Beast X Max 62%, Flow100@Lofree 96%, Xbox One Game Controller 100%; all online/not charging. Razer BlackShark interfaces were present but command21 had no reply; Logitech C547 receiver had no reading. No old levels reused. New target VIDs 25A7/3554 absent, so physical Areson/Fantech/R11 exchange is NOT verified.
- Exclusive probe intentionally stopped only the exact old owned D: test app (PID37568, path/hash/DLL/command checked), then restored its unchanged accepted F0D38 executable/manual-profile, PID34744. Intentional forced stop is not a spontaneous crash/natural exit0. New candidate ran headless ONLY; GUI/soak not run. Desktop/installed copies untouched.

Evidence: `D:/Ai/Codex/2026-12-04/halobattery-wave3-compx-batch1/`. Full report: [phase3-wave3-compx-batch1.md](docs/migration/phase3-wave3-compx-batch1.md). Exact next step: STOP and await maintainer before HyperX. Final source/runtime postcheck receipt records the built input hashes and restored process identity.

## Historical completed - Phase 3 Wave 3 Task 9: Pulsar and direct shared helpers (2026-12-04)

Authority: maintainer accepts Turtle Beach and authorizes ONLY Pulsar + pulsar_models + compx + atk_bitmouse through attachment2822a92b-ee64-4b89-94b7-77e4307f2d59/Pasted text.txt. Implementation and required checks COMPLETE. STOP BEFORE OTHER COMPX CONSUMERS, MOUSE_ACTIVITY, REMAINING SMALL WAVE3 BATCHES AND PHASE4. No Desktop/installed replacement, Git push, PR update, release or tray registry cleanup.

- Added7productionfiles: Shared/CompXProtocol.cs, Pulsar/BitMouseProtocol.cs, Pulsar/PulsarModelNames.cs and4PulsarProvider partials (main,Tables,Protocol,Readers). OnlyPulsar is registered. CompX/BIT/model names remain non-provider helpers. Exact native output/feature requests, checksums, source metadata gates, per-model routes, caches and aliases follow immutable Python.
- Root AST audit matches PIDS7vendors/39devices,2modelPIDs,2SonixPIDs,2receiveraliases,4kindoverrides, BIT373B1216, and41model-namegroups/138uniqueIDs/CID87 with all gaps/colourway folds/order preserved. Shared receiver PID5406 does not determine the paired model. Modelquery0x10 runs only after a valid level for3710:5406/3510; failed/unknown name caches an empty string until removal, without invented periodic retry.
- CompX uses17-byte report8/0x55 checksum, percentage0..100, nonzero cable flag, BE voltage and existing desired-access0 caps reader. Source unknowncaps remains eligible; fallback tosourcefirstcollection occurs evenifall knownlengths arebad. Metadata includes cachedNone and noexpiry/absenceeviction. Its cache is explicitly per-provider-owned in C# (DI scope ratherthan mutablePythonglobal) so cancellation rollback cannot erase future unrelated consumers; future consumers use their own reusable helper instance.
- BITMOUSE uses64-byte checksummed commands7/15 onff05:1 only; sequence/tail bytes are NOT charging/voltage. Level0 is rejected by read_power, not its rawparser. Fourflush30ms,100ms reads, real monotonicStopwatch700ms percommand are preserved. Sonix uses65-byte feature/report0+wire64/checksum,50msdelay,exactcommand/levelgate; wiredPID suppliescharging. Sonix retains source separatekeys/noasleepcache. No new other consumer/protocol fallback.
- Source only2receiveraliases (3554:F58C and373B:1273 ->3554:F58A); do not infer all wired PIDs share a receiver. Last/Models/Aliases/ViaCable/Caps state snapshots roll back on cancellation. Handles finallyclose; pre/postIO/finalchecks rejectlate readings, including directBITcancel afterDispose. Present-but-silent cache neverexpires; postcablegrey clearscharge/usesbaseReceivername,wakeoninput; actualremoval dropssourcecache/modelstate. Native write-1 conventions are reconstructed locally only for provennativebackends, preserving raw injected IO exceptions. No frozen transport edit.
- Registry50instances/49distinctnames, source position JBLQuantum350 -> Pulsar -> HyperXAlpha2. Helpers notregistered; prior49provider relativeorder/logic unchanged. Fouroldtestfiles contain ONLY admission-expectation updates.
- Release:0errors/0warnings,9.97s. Full.NET:2047passed/0failed/0skipped,22s. Independent TRX multiset/outcome check retains ALL1928baseline cases +119new (117units:23CompX+23BIT+20models+41Pulsar+10native, plus2goldenorders). Firstbuild had3CS8752 errors in new goldenfixture target-typed paramsBus[] calls; fixed only explicit newBus type at4callsites, no input/oracle/assertion/productionchange. Initial log/manifest retained. Final tests unchanged and allpass; no deleted/skipped/weakened cases.
- Golden:23049/28659(80.42%) bothorders, all22176previous +873new:83pulsar+19pulsar_models+724compx+47atk_bitmouse. New832individual+41grouped (8poll+3aliases+28outputcaps+2querycaps),35namedcontexts. Overall21724individual+1325grouped;5610later observations pending, notskippedtests. SourceNonewrite has a fixed int0 fake-return boundary while rawassertionwire retainsNone; production ignores that output count. Aliasouterpolls with real time are excluded by exporter, but all sourcecycles stillrun/assert; aliases sampled atactualsourceordinals. Metadatahelperobservations execute realcache/query with independently unavailablefakecaps, no futureconsumerport. Expected/transcripts assertion-only.
- FreezePASS:366shell(including3accepted identityfiles),311protected,167Python,6native/hidapi,24JSON,Genericengine,all4existingcsproj,activitygate/listener and allpriorproviders SHA-identical. Of542oldproductioninputs ONLY allowedRegistrychanged;7newfiles bring currentcompiledmanifest to549. Core/Tray direct+Release/AOT graphs WindowsAppSDK/UseWinUI-free. No newpackages/toolchain/C:installation/defaultD:/Dev DLL edit.
- NativeAOT:exit0,0errors/0warnings including noIL2xxx/IL3xxx; noCoreCLR/clrjitpayload. EXE SHA256 `49913C13714932B31A77655C0869FEF15E67F55E9F471E42C0DB17EA24E8409F`; hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitlyset acceptedHALOBATTERY_HIDAPI_PATH; publishedDLL matchesacceptedpatch exactly.
- Actualnewheadlessprobe PID41888:exit0,validJSON,4.01s,16HIDinterfaces,0errors,noXAMLwindows/modules/noCoreCLR/clrjit. Actualacceptedreading ONLY RazerBlackSharkV2Pro(2023):19%,online/notcharging. All7PulsartargetVIDs absent; physicalPulsar/CompX/BITexchange NOTverified. No earlierFlow/Beast/G502 levelsreused; newGUI/soak NOTrun.
- Exclusiveprobe intentionally force-stopped only exactoldownedD:testapp afterpath/hash/DLL/commandchecks (not spontaneous crash/naturalexit0), then restored itsunchangedacceptedF0D38exe/manual-profile,PID37568. Desktop/installedcopiesuntouched. All build/test/probetasksfinished.

CompX724 and atk_bitmouse47 observations are COMPLETE/COUNTED HERE; future CompX/mouse_activity batches must reuse the helpers without counting them again. Evidence D:/Ai/Codex/2026-12-04/halobattery-pulsar/. Fullreport [phase3-pulsar.md](docs/migration/phase3-pulsar.md). Final postchecks PASS: all549 compiled inputs unchanged; only the3 permitted documentation files changed among2356 tested inputs. Old runtime PID37568 alive at exact prior path/hash/profile; candidate EXE/DLL hashes unchanged; no pending owned build/test/compiler. git diff --check exit0 (existing line-ending advisories only). Exact next step: STOP and await maintainer before any small Wave3 batch. Do not repeat completed checks or start another consumer automatically.

## Historical completed - Phase 3 Wave 3 Task 8: Turtle Beach (2026-12-04)

Authority: maintainer accepts SteelSeries and authorizes ONLY Turtle Beach through attachment f02c3eef-bde4-4fa6-a3ee-3ca816f068c7/Pasted text.txt. Implementation and required checks COMPLETE. STOP BEFORE PULSAR (WAVE 3 TASK 9), OTHER WAVE 3 AND PHASE 4. No Desktop/installed replacement, Git push, PR update, release or tray registry cleanup.

- Added five production files: four TurtleBeachProvider partials (main, Tables, Protocol, Readers) plus TurtleBeachNativeSession. Preserved source SInf opener, captured GSI ask and existing reporter-supported INFERRED fresh-token fallback; fragmented JSON scanning, updater/GSI values, exact CoAP/RACE requests and read budgets; family aggregation/keys, nullable charging and300s asleep cache. Root AST audit matches all six model/allowlist/key tables and all three62-byte source asks exactly.
- Release policy: only VID10F5. Eight known PIDs, seven enabled. Held600X/PID2232 NEVER enters ordinary PollAsync/probe; experimental helpers require explicit calls/opt-in and are never selected by environment/probe/availability. Confirmed AtlasAir225E uses ONLY SInf/GSI even when silent, never CoAP. 7002250/2251/2253 uses CoAP with charging unknown. Product names/keys and first PID source carrying a level follow Python, not the on-device nickname.
- Frozen shared IHidDevice has no GET_INPUT_REPORT. A new provider-local session uses the accepted DLL's existing hid_get_input_report, preserving one raw HIDAPI handle across opener/write/controlGET/close. No feature/interrupt substitution, internal-device-layout guessing or shared/native/csproj edit. Raw signed write counts remain raw: SInf requires exact62; CoAP accepts nonnegative, refusesnegative/exception. SafeHandle, serialized IO/Dispose and pre/postIO/final cancellation protect ownership; cached mutations roll back on cancellation, including a deterministic cancellation after fresh-cache assignment.
- Backend isolation: Registry supplies the original transport before wrapping the shared enumeration cache. A statically typed .NET10 UnsafeAccessor reads the frozen HidApiNative.api field (not reflection and not an opaque device-handle layout) to reuse its actual API. Injected APIs retain their matching control-input capability; unsupported fake/custom/opaque caches are unavailable-safe, never silently replaced by real native hardware. Both injection cases pass unit tests; the exact accessor path also executes in the successful AOT probe's Registry creation.
- JSON is NativeAOT-safe JsonDocument/Utf8JsonReader/Utf8JsonWriter, no reflection serialization. Source brace/escape/ASCII scanning, framing min-clamp, truthiness, strict GSI tag selection, newest valid fields and Python int conversions are preserved. Typed nonfinite path metadata retains Python NaN/Infinity and duplicate-property overwrite semantics without confusing legitimate objects with sentinels. Source charging=None is explicitly represented in the frozen bool contract as Chargingfalse/ChargingKnownfalse; raw golden oracles remain unchanged and semantic normalization is assertion-only.
- Registry49 instances/48distinct names, source relative position AttackShark R5 -> TurtleBeach -> URX. Prior48 provider order/logic preserved. Four old test files contain ONLY admission-expectation updates.
- Release:0errors/0warnings,29.39s. Full.NET:1928passed/0failed/0skipped,23s. Independent TRX multiset/outcome check retains ALL1815baseline cases +113new (111units:59protocol+37integration+15native, plus2golden-order cases). No test deleted/skipped/weakened. First complete build/test run passed.
- Golden:22176/28659(77.38%) in both orders, all21131previous +1045TurtleBeach. New1017individual +28grouped (16poll,3directstatus-router,9nesteddrain) from25named source contexts. Overall20892individual+1284grouped;6483later observations pending, not skippedtests. Expected/transcripts are assertion oracles only; source literals supply queues/time/overrides. Exporter omits get_input_report and one source lambda-write; strict independent session assertions still execute/check every GET7/62 and source read budget. Seven outer successful source polls are excluded by exporter realtime-cachewrite rules, but still execute/assert success; their nested drain records are counted. No source/corpus edits or fabricated control-GET transcript events.
- Freeze PASS: all366shell (including3accepted tray identity files),311protected,167Python,6native/hidapi,24JSON,Generic engine,all4existingcsproj,activity gate/listener and prior providers SHA-identical. Of537old production inputs ONLY permitted ProviderRegistry changed;5new files bring compiled manifest to542. Core/Tray direct and Release/AOT transitive graphs contain no WindowsAppSDK/UseWinUI. No new packages/toolchain/C: installation/default D:/Dev DLL edit.
- NativeAOT:exit0,0errors/0warnings including noIL2xxx/IL3xxx; noCoreCLR/clrjit payload. EXE SHA256 `F78FE742DA16C9BBBBC3A2561A7585750948134EB6C0D668A9C0DDFA868E6D4F`; hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitly set accepted HALOBATTERY_HIDAPI_PATH; copied DLL matches the accepted patch exactly.
- Actual new headless probe:PID56844,exit0,validJSON,3.77s,22HID interfaces,0errors,noXAML windows/modules,noCoreCLR/clrjit. Actual readings ONLY Razer BlackShark V2 Pro (2023):19%, and Flow100@Lofree:95%; bothonline/notcharging. TurtleBeach VID10F5 absent; physical TurtleBeach exchange NOTverified. Earlier levels were not reused. New candidate ran only the headless probe, not GUI/soak.
- Exclusive probe intentionally force-stopped only the exact old owned D: test app after path/hash/DLL/command checks (not a spontaneous crash or naturalexit0), then restored its unchanged accepted F0D38 executable and manual-profile,PID15904. Desktop/installed copies untouched. All build/test/probe tasks finished.

Evidence D:/Ai/Codex/2026-12-04/halobattery-turtlebeach/. Full report [phase3-turtlebeach.md](docs/migration/phase3-turtlebeach.md). Final postchecks PASS: all542 compiled inputs unchanged; only the3 permitted documentation files changed among2338 tested inputs. Old runtime PID15904 alive at exact prior path/hash/profile; candidate EXE/DLL hashes unchanged; no pending owned build/test/compiler. git diff --check exit0 (existing line-ending advisories only). Exact next step: STOP and await maintainer before Pulsar. Do not repeat completed checks or start another vendor automatically.

## Historical completed - Phase 3 Wave 3 Task 7: SteelSeries (2026-12-04)

Authority: maintainer accepts ASUS and authorizes ONLY SteelSeries + Elite through attachment f19b33c8-464d-4918-b2e3-97c1cb3b8dad/Pasted text.txt. Implementation and required checks COMPLETE. STOP BEFORE TURTLE BEACH (WAVE 3 TASK 8), OTHER WAVE 3 AND PHASE 4. No Desktop/installed replacement, Git push, PR update, release or tray registry cleanup.

- Added five production files: four SteelSeriesProvider partials (main, Tables, Protocol, Readers) and SteelSeriesEliteProvider. Preserved all Nova/Rival/Aerox parsers, GameBuds active-bud minimum, six classic exchange families, exact model/range/framing gates and Elite multi-handle power/battery/direct-reply merge. Root AST audit independently matches all 56 table entries and their order/values.
- Source corrections: both modules use ONLY VID1038. Main caches ONLY classic PID -> answered path, including accepted off/status-only replies. There is NO retained battery cache, alias map or cross-PID cable/receiver dedup in this source; do not invent them from the task shorthand. Elite supports ONLY2244, remembers the accepted output path and retains it across absence; spare battery is ignored. Buds aggregate only out-of-case headset levels, not the case.
- Source transport details: Nova writes two-byte00b0; mice write64-byte00aa01/00d2 with3x6x100ms reads. Classic Pro Wireless uses31-byte41aa/40aa, with zero-report-ID fallback ONLY when no reply was accepted, never after accepted off/status-no-battery; charging remains unknown. Nova Pro uses06b0 and nine steps. Main native negative writes remain ignored through proven-backend-only local IOException normalization. Elite treats both -1 and IOException as refusal and 0 as accepted, so needs no normalization flag. No shared/native transport edits.
- Elite opens all interface3 collections in source order (ffc0 first), writes only vendor collections, reads every handle in the current round even after both fields arrive. Direct offline sets power and continues that round; unsolicited07b5 offline exits immediately. Source1s/10ms silent-read budget, handle-finally cleanup and cancellation rollback of path caches are preserved. No late reading/cache publication after observed cancellation.
- Registry48 instances/47distinct names, exact relative Python position Centurion -> SteelSeries -> Elite -> JBL. Prior46 provider order/logic preserved. Five old test files contain ONLY admission-expectation updates.
- Release: 0 errors / 0 warnings, 25.34s. Full .NET: 1815 passed / 0 failed / 0 skipped, 25s. Independent TRX multiset/outcome check retains ALL1701 baseline cases +114new (112unit cases:72main+32Elite+8native, plus2golden-order cases). No test deleted/skipped/weakened. First complete build/test run passed.
- Golden: 21131/28659 (73.73%) in both orders, all20201previous +930new (716steelseries+214elite). New860individual (693+167) +70grouped (23+47) from43named independent source contexts (12+31). Overall19875individual+1256grouped;7528later observations pending, not skippedtests. Expected/transcripts are assertion oracles only; source literals supply state, closure mocks and clocks. No source-ordinal exclusions needed. Native-impossible malformed Python battery fields use nullable typed pure-parser inputs without clamping.
- Freeze PASS: all366shell (including3accepted tray identity files),311protected,167Python,6native/hidapi,24JSON,Generic engine,all4existingcsproj,activity gate/listener and prior providers SHA-identical. Of532old production inputs ONLY permitted ProviderRegistry changed;5new files bring compiled manifest to537. Core/Tray direct and Release/AOT transitive graphs contain no WindowsAppSDK/UseWinUI. No new packages/toolchain/C: installation/default D:/Dev DLL edit.
- NativeAOT: exit0,0errors/0warnings including noIL2xxx/IL3xxx; noCoreCLR/clrjit payload. EXE SHA256 `4694369362EF78E8CEECDE10673AF23595AB658FAD92FA1241BE7E555B398582`; hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitly set accepted HALOBATTERY_HIDAPI_PATH; copied DLL matches the accepted patch exactly.
- Actual new headless probe: PID51628, exit0, validJSON,4.07s,22HID interfaces,0errors,noXAML windows/modules,noCoreCLR/clrjit. Actual readings ONLY Razer BlackShark V2 Pro (2023):20%, and Flow100@Lofree:92%; bothonline/notcharging. SteelSeries VID1038 absent, so physical SteelSeries/Elite exchange NOTverified. Earlier Beast/G502 readings were not reused. New candidate ran only the headless probe, not GUI/soak.
- Exclusive probe intentionally force-stopped only the exact old owned D: test app after path/hash/DLL/command checks (not a spontaneous crash or naturalexit0), then restored its unchanged accepted F0D38 executable and manual-profile, PID16212. Desktop/installed copies untouched. All build/test/probe tasks finished.

Evidence D:/Ai/Codex/2026-12-04/halobattery-steelseries/. Full report [phase3-steelseries.md](docs/migration/phase3-steelseries.md). Final postchecks PASS: all537 compiled inputs unchanged; only the3 permitted documentation files changed among2324 tested inputs. Old runtime PID16212 alive at exact prior path/hash/profile; candidate EXE/DLL hashes unchanged; no pending owned build/test/compiler. git diff --check exit0 (existing line-ending advisories only). Exact next step: STOP and await maintainer before Turtle Beach. Do not repeat completed checks or start another vendor automatically.

## Historical completed - Phase 3 Wave 3 Task 6: ASUS (2026-12-04)

Authority: latest direct maintainer attachment `034e1145-d3fb-455f-a236-4713c68d45f9/Pasted text.txt` accepts MCHOSE and authorizes ONLY AsusProvider, its explicit admission/tests/docs. COMPLETE. STOP BEFORE STEELSERIES (WAVE3 TASK7), OTHER WAVE3 AND PHASE4. No Desktop/installed replacement, Git push, PR update/release or tray registry cleanup.

- Added four new AsusProvider partial files: main,Protocol,Readers,Omni. Exact0B05mouse/OMNI/SpeedNova/StrixGo/TUFH3 commands, lengths, collection gates, per-receiver routing, scale/voltage parsing, name keys and first-or-charging dedup follow immutable Python. All51known/OMNImouse/keyboard table entries and order independently match source AST. OMNI selects firstknownmouse+keyboard per receiver; SpeedNova requires exact64-byte positive Azoth96HE identity before suppressing the Harpe receiver route.
- Source corrections: ASUS has ONLYVID0B05; no retained battery/asleep/pathcache or separate legacy alias map. Silent/standby/offline paths omit readings rather than invent grey cached state. Only TUFsettled[path]bool persists. Headsets select firstunknown-or>=64feature caps in enumeration order, anyinterface/page; the TUFintro's interface3 is not a runtime filter. Strix cable charging is forced only when the chosen identity is18D7, not merely when that cable is present. No guessedfallback/mode/configuration writes added.
- Mouse _ask preserves16nonblocking stale-drain reads,3writes/8reads,300msread budget, error/zero termination and source report-ID stripping. Headsets preserve35mssend/read delay,3attempts only for empty/read-error, and immediate completion on firstnonempty malformed frame. TUF requires two03battery frames separated3s, max2rechecks;05chargesimmediately,unknownstaysunknown,newestlevelwins,priorconfirmedfalse skipswait. Proven-native output/feature-1 normalization is ASUS-local; raw injected exceptions retain source semantics. Handles close in finally; pre/postIO cancellation and guarded settlement snapshot rollback prevent late publication/cache updates.
- Registry46instances/45distinctnames, sourceorder Nintendo -> ASUS -> GS3075T. RemovingASUS preserves prior45order and bothJBLsourceName=jbl. Fiveexisting admission-only expectations updated for this one new provider; no old provider/runtime logic changed.
- Release0errors/0warnings11.34s; full.NET1701passed/0failed/0skipped21s; independentTRXmultiset/outcome check retains ALL1642baseline+59new(57unit+2goldenorder). NativeAOTexit0/0errors/0warnings/noIL2xxx/IL3xxx and noCoreCLR/clrjitpayload. Firstbuild0/0and1699pass/2newgoldenfail; fixed wrong sourceoracleordinal in one TUF fixture, not production behavior. All3sourcefailurecalls still execute; source Recorder.profile excludes read-error/silent calls due realtime.sleep(0), onlyfirstopen-error has frozenoracle. Original logs/TRX and source-ordinal correction receipt retained.
- Golden20201/28659(70.49%), forward/reverse: all19188previous+1013ASUS. New579individual+434grouped(136fullheadsetframe,168nestedAt,53poll,53nestedBody,24nestedKeep),62distinct sourcecontexts(33poll+30frame,1shared). Overall19015individual+1186grouped;8458later observations pending, not skippedtests. Actual production helpers/typed observers reconstruct missing closure context from fullSOURCEINPUTS/namedsource fixtures; Expected/transcripts only assert results/completewire+enumeration+cardinality.
- FreezePASS:366shell(including3identityfiles),311protected,167Python,6native/hidapi,all24Wave2JSON,Genericengine,all4existingcsproj,KeyboardActivityGate/Win32KeyboardActivityListener andallpriorproviderlogic. Of528oldproductioninputs ONLYpermittedProviderRegistrychanged;4newfiles bring finalmanifest to532. Core/Tray direct+Release/AOT graphs WindowsAppSDK/UseWinUI-free. No newpackages/toolchain/C:installation/defaultD:/Dev DLL edit.
- Local NativeAOTEXE SHA256 `6A322A5A4403205F61CD65A709D213D8617C9931194235C0949D8F7D33199E18`; hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitly set accepted HALOBATTERY_HIDAPI_PATH; copied DLL matches exactly.
- Actualnewheadlessprobe PID9120:exit0,validJSON,2.53s,17HIDinterfaces,0errors,noXAMLwindows/modules/noCoreCLR/clrjit. Actual readings: Razer BlackShark V2 Pro (2023): 20%,online=True,charging=False; WLmouse Beast X Max: 66%,online=True,charging=False; G502 X PLUS: 80%,online=True,charging=False. ASUSVID0B05absent; physicalASUSexchange NOTverified. No earlier readings reused.
- Exclusiveprobe intentionally force-stopped only exactoldownedD:PID53944 afterpath/hash/DLL/commandchecks (not spontaneous crash/naturalexit0), then restored unchanged acceptedF0D38GUI/profile,PID52976. NewASUSGUI/soak NOT run. Desktop/installed copies untouched. Allbuild/test/probetasksfinished.

Evidence `D:/Ai/Codex/2026-12-04/halobattery-asus/`. Fullreport [phase3-asus.md](docs/migration/phase3-asus.md). Exactnextstep: STOPandawaitmaintainer beforeSteelSeries/Wave3Task7. Do not repeat completed checks or start nextprovider automatically.

## Historical completed - Phase 3 Wave 3 Task 5: MCHOSE and keyboard activity (2026-12-04)

Authority: latest direct maintainer attachment `1d1ccbde-098a-4c57-b9e8-1cbca1462167/Pasted text.txt` accepts Corsair and authorizes ONLY four MCHOSE providers plus shared atk_activity helper. COMPLETE. STOP BEFORE ASUS (WAVE3 TASK6), ATK_KEYBOARD, OTHER WAVE3 AND PHASE4. No Desktop/installed replacement, Git push, PR update/release or tray registry cleanup.

- Added nine production files: four main MchoseProvider partials, MchoseK99Provider, MchoseKbProvider, MchoseV9Provider, KeyboardActivityGate and Win32KeyboardActivityListener. Main provider preserves inverted5253 feature exchanges, G7 smoothing, A5/3837/MC/headset dialects, target/collection gates, retries and identity caches. All frames name the immutable Python/upstream sources. Known-native feature/output -1 normalization is local to main/K99; old transport and Corsair stay frozen. Late cancellation rolls back reading/identity/smoothing/retry state and closes handles.
- Activity helper is NOT a provider. Exact instance-path normalization,10sactive window,30swake floor and300shold; pureWin32 RID_HEADER+RIDI_DEVICENAME only, no key contents/HIDwrites/XAML/visible window. HWND/class/GCHandle/thread/registration retire on owner thread. Start/cancel/close are generation-bound; cancellation callbacks retire outside locks, avoiding deadlock; failedWM_CLOSEpost has thread-quit fallback and pump checks stop flag. A process registration guard prevents another listener instance stealing its keyboard target. Future simultaneous ATK users must reuse a shared injected listener/source, not start a competing registration.
- K99 uses source GLW/checksum and paused/hold/retry state. Existing background-provider contract owns an activity/wake lease; a60sdefault topology/paused-state heartbeat keeps it healthy without UI polling. Activity/explicitrefresh can wake it sooner. One-shot/headless polls close the listener before returning; watch cancellation closes it. Configurable global scheduler interval propagation into this new background heartbeat was not added to frozen host/coordinator code.
- Corrected stale audit descriptions rather than inventing wire behavior: frozen mchose_kb.py accepts ONLY20-byte checksum replies (19bytes is commandbody, not a wired exception); frozen mchose_v9.py sends ONLY64-byte556501 output and has NO65-byte fallback or path/charging cache. Exact source/golden behavior is preserved and negative tests enforce those refusals.
- Registry45instances/44distinctnames, exact Python order: WLmouse -> Mchose -> K99 -> V9 -> Bluetooth; Kb afterHyperXNgenuity beforePhoneLink. Helper has no registration. Five existing admission-only expectations updated for4new providers, including old WLmouse adjacency and Corsair count. All1536old testName/outcome entries retained; no old provider logic changed.
- Release0errors/0warnings11.52s; full.NET1642passed/0failed/0skipped19s; all1536baseline+106new(34main+58keyboard/V9/nativewrite+12activity/nativeOS+2goldenorder). NativeAOT exit0/0errors/0warnings/noIL2xxx/IL3xxx and noCoreCLR/clrjit payload. First run0/0build,1639pass/3fail0skip: JSON literal+and& versus Unicode-escaped strings in new comparison keys, plus old adjacency expectation. Fixed semantic string canonicalization and exact new admission expectation only; initial logs/TRX retained.
- Golden19188/28659(66.95%), forward/reverse: all18516previous+672new. Per module mchose482,K9920,Kb66,V943,atk_activity61. New486individual+186grouped(67poll,79G7smoothing,40activity),86named independent source scenarios. Overall18436individual+752grouped;9471later observations pending, not skippedtests. Expected/transcripts are assertion oracles only; Python-only native type boundaries and source-mocked callback/real-clock exporter projections are explicit.
- FreezePASS:366shell(including3identityfiles),311protected,167Python,6native/hidapi,all24Wave2JSON,Generic engine,all4existingcsproj. Of519oldproductioninputs ONLY ProviderRegistry.cs changed;9newfiles bring finalmanifest to528. Core/Tray direct+Release/AOT graphs WindowsAppSDK/UseWinUI-free. Two actual nativeOS lifecycle tests passed, including8concurrentcancel/dispose cycles, invisible message-only HWND, restart, successor and competing-target guard; no injected keys or HID commands.
- Local NativeAOT EXE SHA256 `49622B496AADBF741ED03D63BDA586841344DD512BE94C363A5CEE8694D5ECC9`; hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitly use accepted patched HALOBATTERY_HIDAPI_PATH; copied DLL matches exactly. No package/tool install or defaultD:/Dev DLL edit.
- Actual new headless probe PID40092:exit0,validJSON,4.94s,16HID interfaces,0errors,noXAMLwindows/modules/noCoreCLR/clrjit. Actual reading ONLY RazerBlackSharkV2Pro(2023):22%,online=True,charging=False. All6target MCHOSE VIDs absent, so physical new-model exchange NOT verified. Do not reuse earlier Flow/Beast/G502 readings or claim NativeAOT RawInput was exercised on an absent K99; nativeOS tests are separate.
- Exclusive probe intentionally force-stopped only exact old owned D: PID52956 after path/hash/command checks, not a spontaneous crash/natural exit0. Finally restored unchanged accepted F0D38GUI/profile, PID53944. New MCHOSEGUI/soak NOT run. Desktop/installed copies untouched. All build/test/probe tasks finished.

Evidence `D:/Ai/Codex/2026-12-04/halobattery-mchose/`. Full report [phase3-mchose.md](docs/migration/phase3-mchose.md). Exact next step: STOP and await maintainer before ASUS/Wave3Task6 or ATK_KEYBOARD. atk_activity's61observations are completed here and must NOT be counted again in mouse_activity.

## Historical completed - Phase 3 Wave 3 Task 4: Corsair (2026-12-04)

Authority: latest direct maintainer attachment `cdade58b-ee33-42c7-863f-e7ea4de65f39/Pasted text.txt` accepts all Wave2 and authorizes ONLY Corsair. COMPLETE. STOP BEFORE MCHOSE (WAVE3 TASK5), OTHER WAVE3 AND PHASE4. No Desktop/installed replacement, Git push, PR update, release or tray registry cleanup.

- Added four new `CorsairProvider` partial files: exact legacy firmware/heartbeat/battery, HS80 direct/wireless/powered-off cable, Bragi session/routes/confirmation and M65/XT reply dialects, Sabre v3 battery/charge and Void Elite. Collection gates, deadlines, request bytes, error paths, stable keys and cable/receiver dedup mirror immutable Python. No invented commands or session-close frames; HID handles always close. No persistent Corsair reading cache was invented because the Python provider has none.
- Ordinary poll reads no report caps and never enters software mode or login. Source diagnostic-only mode is a separate explicit opt-in API, not selected by ambient HALO_PROBE or ordinary headless probe. The existing read-only caps adapter is used only there. Native write negative returns are locally reconstructed from IOException only for a proven native backend (direct transport autodetection or explicit registry capability for default GUI/direct-native probe). Opaque caller caches are not guessed; raw injected exceptions retain source semantics. Shared transport/native/Generic code is unchanged.
- Registry41instances/40distinct names, exact relative Python import order: Astro -> Corsair -> KrakenV4. Prior40instances preserve their relative order; both JBL modules still use source Name=jbl. Four existing admission-only expectations updated for this one new admitted provider. No old protocol logic changed.
- Release build:0errors/0warnings,11.06s. Full.NET1536passed/0failed/0skipped,11s. Independent TRX multiset/outcome check preserves ALL1460baseline cases +76new (73unit cases +3golden/scenario cases). NativeAOT publish exit0,0errors/0warnings including IL2xxx/IL3xxx; noCoreCLR/clrjit payload. First successful build had one xUnit2031 style warning, then corrected without changing assertion meaning; initial logs/TRX retained.
- Golden18516/28659(64.61%), forward/reverse: all17838previous +678Corsair. New634individual helpers +44groupedpoll observations across34named independent source fixtures. Aggregate17950individual+566grouped;10143later-wave observations pending, not skippedtests. All6source Sabre failure calls execute; only2write-exception calls have frozen poll oracles, and4additional calls are asserted separately. Malformed Python-only scalar/list bytes map to an empty native read before executing the actual parser; this projection is explicit. Expected outputs/recorded transports are assertion oracles only.
- FreezePASS:366shell(including3accepted identityfiles),311protected,167Python,6native/hidapi,all24Wave2JSON,Generic engine and all4existingcsproj. Of515priorproductioninputs ONLY ProviderRegistry.cs changed;4newCorsairfiles bring final production/input manifest to519. Core/Tray direct+Release/AOT graphs remain WindowsAppSDK/UseWinUI-free. No packages/toolchain installed or existing defaultD:/Dev DLL changed.
- Local NativeAOT EXE SHA256 `6D6663E3EE396EEBDD7C0B1DE32A5187D36C2DA4E0B21C64FC522B44F393D0F2`; published hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitly set HALOBATTERY_HIDAPI_PATH to the accepted patched D: DLL, and copied DLL hash matches exactly.
- Actual new headless probe PID52904:exit0,validJSON,3.78s,22HID interfaces,0errors,noXAMLwindows/modules,noCoreCLR/clrjit. Accepted readings: Razer BlackShark V2 Pro(2023):23%,online=True,charging=False; Flow100@Lofree:86%,online=True,charging=False. Corsair VID1B1C absent: physical Corsair exchange NOT verified, no other earlier readings reused.
- Exclusive probe stopped only the exact old owned D: app after path/hash/command checks. This was an intentional forced test stop, not a spontaneous crash/natural exit0. Finally restored unchanged accepted F0D38 executable/profile, PID52956. New Corsair GUI/soak NOT run. Desktop/installed versions untouched. All build/test/probe tasks finished.

Evidence `D:/Ai/Codex/2026-12-04/halobattery-corsair/`. Full report: [phase3-corsair.md](docs/migration/phase3-corsair.md). Exact next step: STOP and await maintainer instruction before MCHOSE/Wave3task5. Do not repeat completed checks or start another vendor automatically.

## Historical completed - Phase 3 Wave 2 Batch 3 / Wave 2 complete (2026-12-04)

Authority: maintainer attachment 93693e8e-66a5-4dcf-a0dd-e5a957ca0e3f accepts Batch 2 and authorizes ONLY the final eight links_and_retention profiles. COMPLETE: Wave 2 is 24/24. STOP BEFORE CORSAIR (WAVE 3 TASK 4), REST OF WAVE 3 AND PHASE 4. No Desktop/installed replacement, Git push, PR update or publication.

- Added eight fixed embedded JSON definitions: hyperx_alpha_wireless, hyperx_cloud_flight, hyperx_ngenuity, jbl_hidv3, jbl_quantum350, nzxt, urx and vaxee. Directory.Build.targets explicitly lists all24; GenericHidDefinitions uses the fixed admission list. Typed sequences, numeric byte order/sign/mask/scale, bounded curve segments, product identity, candidate selection and independent cache policies express all eight without executable vendor hooks, reflection, resource scans or expression engines.
- Conditional sequences preserve source distinctions between failed send, read exception, silence, disconnected link and malformed matching reply. Q350's off link skips49; Vaxee still asks charge after bad battery; Alpha asks charge then level and can show charging with unknown level; Ngenuity missing link still asks battery. Flight uses an exact327-point reviewed middle table, source low linear/ties-to-even and high constant, with the original15/20-byte no-header parser and strict4107 charging threshold.
- URX uses full VID/PID/interface/page/usage plus collapsed-whitespace/full-casefold exact Core75 identity. Unicode ASCII-fold mappings were checked exhaustively. Only canonical33-byte VIA GET7 is submitted; patched hid_write supplies source-equivalent zero padding to output caps and returns actual count. Exact returned caps count is required, with input/output33..32768 or source33 fallback. No new or configuration command is sent.
- Source selection/cache differences are explicit: NZXT queries both PIDs, displays first charging but caches last answered PID; Vaxee dedups before cable ordering and clears expired/removed cache; Ngenuity retains charging knowledge and clears only absent PID; JBL picks last valid until charging, preserves indefinite offline state and source Name=jbl. Registry has40instances/39distinct names because the two independent JBL modules intentionally share jbl; existing coordinator owner indices already distinguish them. Old provider logic and16oldJSONs remain unchanged.
- Release0errors/0warnings10.06s; NativeAOT0errors/0warnings/noIL2xxx/IL3xxx and noCoreCLR/clrjit payload. Full .NET1460passed/0failed/0skipped10s. Independent TRX multiset/outcome check preservesall1246baseline+214new. Existing registry literals expanded; universal foreign-frame assertion now explicitly validates Flight's sourced charging-only shape for its NEW theory row, preserving all old16profiles' assertions. No case removed/skipped/weakened.
- Golden17838/28659(62.24%), bothorders: allold17269+569new. New449individual(440pure+9guardedURX_query)+120grouped across74independent namedpollfixtures, plus12supplemental source scenarios outside the frozen count. Total17316individual+522grouped;10821later-wave observations pending, not skipped tests. Expected/transcripts only supply comparison oracles; source-declared exporter projections for named exception overrides and impossible Python/native types are explicit. Additional independent Python-data audit237310 comparisons is supplemental, not C# golden count.
- FreezePASS:366shell(including3accepted identityfiles),311protected,167Python,6native/hidapi,allold16JSON and all existingcsproj SHA-identical. Of502oldproductioninputs only7approvedgeneric/admission/resource-list files changed;5newgenericC#helpers and8newJSON bring final compiled-input manifest to515. Core/Tray direct+Release/AOT graphs remain WindowsAppSDK/UseWinUI-free. No new packages, C: installation, defaultD:/Dev DLL edit, tray registry cleanup or publication.
- Exact local NativeAOT EXE SHA256 `323E6F648D6DCD7BE5096C0AF8123B99A1FBBC03B156F73289A4ADFBB8622268`; published hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitly set HALOBATTERY_HIDAPI_PATH to the accepted patched DLL; copied hash matches exactly.
- Actual new headless probe PID5560:exit0,validJSON,3.98s,22HID interfaces,0errors,noXAMLwindows/modules,noCoreCLR/clrjit. Accepted readings: Razer BlackShark V2 Pro (2023): 25%, online=True, charging=False; Flow100@Lofree: 84%, online=True, charging=False. None of8Batch3target VID/PID pairs was present; no new-model hardware validation or reused prior values claimed.
- Exclusive probe stopped only the exact old owned D: app after path/hash/command checks; forced test stop is recorded as such, not a crash/natural exit0. Finally restored unchanged previous F0D38 executable/profile, PID22820. New Batch3 GUI/soak was NOT run. Desktop/installed versions untouched. All build/test/probe tasks finished.

Evidence D:/Ai/Codex/2026-12-04/halobattery-wave2-batch3/. Full report: [phase3-wave2-batch3.md](docs/migration/phase3-wave2-batch3.md). Exact next step: STOP and await maintainer instruction before Corsair/Wave3task4. Do not repeat completed builds/probes/cleanup automatically.

## Historical completed - Phase 3 Wave 2 Batch 2 (2026-12-04)

Authority: maintainer attachment 4e505b31-f88e-4875-a63b-c17c9bdba701 accepts Batch 1 and authorizes ONLY eight output_and_input profiles plus typed generic engine extensions. COMPLETE. STOP BEFORE BATCH 3 / CORSAIR / REST OF WAVE 3. No Desktop/installed replacement, Git push, PR update or publication.

- Added eight fixed embedded JSON resources: alienware, astro, attackshark_r5, aula, coolermaster, gs3075t, hyperx_alpha2 and logitech_g325. All status request bytes, collection/product gates, report shapes, retries, deadlines, cache and merge rules come from immutable Python providers/tests. No new vendor callback, expression language, reflection fallback, assembly/resource scan, package or csproj change.
- Generic typed extensions cover capped input drain, early query termination checks, stable endpoint ranking, whole-exchange/per-attempt deadlines, monotonic Alpha 2 deadline, optional blocking mode, product-derived names, reply-model identity and OR-charging/max-level merge. Existing policy defaults remain inert. All eight Batch 1 JSONs and old provider logic are unchanged. Static registry has 32 admitted providers in Python relative order; absent cfgmgr32 VIDs never reach HIDAPI.
- Release build: 0 errors / 0 warnings, 9.84s. NativeAOT publish: 0 errors / 0 warnings, no IL2xxx/IL3xxx and no CoreCLR/clrjit payload. Full .NET: 1246 passed / 0 failed / 0 skipped, 9s. Independent TRX multiset/outcome comparison preserves all 1084 baseline cases and identifies 162 new cases. Only existing literal registry expectations were expanded for the eight newly admitted names; no baseline case was deleted/skipped/weakened.
- Golden 17269/28659 (60.26%), forward and reverse, all prior 16884 plus 385. New 329 helper + 56 grouped poll observations across 29 independently reconstructed source fixtures, plus 20 supplemental source scenarios outside the frozen count. Total 16867 individual + 402 grouped; 11390 later-task observations remain pending, not skipped tests. Expected results/transcripts are comparison oracles only; exporter nested enumeration-helper context is independently reconstructed. Malformed Python object inputs impossible at native byte[] boundary explicitly map to an empty read, then execute the real decoder.
- Freeze PASS: all 366 accepted shell entries (including 3 tray identity files), 311 protected entries, 167 Python entries and 6 native/hidapi files SHA-identical. Of 494 prior production inputs, only the generic engine/schema/decoder/admission/resources and ProviderRegistry changed. Core/Tray direct + Release/AOT transitive graphs remain WindowsAppSDK/UseWinUI-free. Existing csproj files and default D:/Dev HIDAPI are unchanged.
- Local NativeAOT EXE SHA256 `A3F2D6FB28FF4D5604F78B197041F8DDE0029406A858891ECCA102F7AF375AA6`; published hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. HALOBATTERY_HIDAPI_PATH explicitly points to the accepted patched DLL during build/publish/probe. Exact copied hash verified.
- New headless probe: actual child PID 55056, exit 0, valid JSON, 0.81s, 16 HID interfaces, 0 errors, no XAML windows/modules, no CoreCLR/clrjit. Actual readings: Razer BlackShark V2 Pro (2023): 27%, online=True, charging=False; WLmouse Beast X Max: 68%, online=True, charging=False. None of the eight Batch 2 VID/PID pairs was present; no new-model hardware validation or reused old readings is claimed.
- The exact previous owned D: ordinary app was stopped solely to avoid overlapping HID polling (forced test stop explicitly recorded, not a crash/natural exit), then restored unchanged with its prior profile, PID 49636. New Batch 2 GUI/soak was NOT run. Desktop/installed copies were untouched. No registry cleanup, commit/push/PR/release. All test/build/probe workers finished.

Evidence: D:/Ai/Codex/2026-12-04/halobattery-wave2-batch2/. Full report: [phase3-wave2-batch2.md](docs/migration/phase3-wave2-batch2.md). Exact next step: STOP and await maintainer instruction before Batch 3; do not repeat completed probes/builds/cleanup automatically.

## Historical completed - Phase 3 Wave 2 Batch 1 (2026-12-04)

Maintainer authorization: attachment49efa479-5564-4622-8e57-b510f54851c3 accepts the runtime corrections and authorizes ONLY GenericHidProtocolProvider plus the eight feature_status profiles. COMPLETE. STOP BEFORE WAVE2BATCH2/3 AND CORSAIR/REST OF WAVE3. No Desktop/installed replacement, Git push, PR update or publication.

- Strict typed JSON definitions use source-generated ProtocolJsonContext; reject unknown/duplicate members, missing required values, explicit invalid nulls, numeric/enum/range/reference errors and oversized resources. Only eight fixed manifest-resource names are admitted. No type/resource scan, dynamic expression, reflection-based serializer or arbitrary user definition path.
- Common engine implements exact sourced SET_FEATURE/GET_FEATURE/OUTPUT/INPUT bytes and report-ID shapes, collection/product/caps gates, source attempts/delays/read budgets, header/echo/length parsers, wired/dongle grouping and per-profile retention. All eight profiles are data-driven; no vendor-switch hook was needed. Metadata uses the accepted read-only desired-access-zero Windows caps adapter, not an opaque hidapi handle. Authoritative cfgmgr32 VID absence causes zero HIDAPI operations. Cancellation cannot publish/cache a completed-late reading; opened handles close on success/error/cancel.
- Static ProviderRegistry admission is in providers/__init__.py order. All prior provider logic and Bluetooth ownership are unchanged. Existing csproj files are unchanged: new Directory.Build.targets explicitly embeds only the eight JSON resources for Core. No new package, SDK or C: installation.
- Release0errors/0warnings; NativeAOT0errors/0warnings/noIL2xxx/IL3xxx. Full .NET1084passed/0failed/0skipped: independent TRX multiset/outcome comparison preserves all983baseline cases,101new. Only three existing registry tests' literal expected lists were extended for newly admitted names; no old test was deleted/skipped/weakened.
- Golden16884/28659(58.91%), forward and reverse, all previous16726retained +158new. New136purehelpers+22groupedpoll observations across19named sourcefixtures;13positive source scenarios and the255/retry/cancellation edges add coverage without inflating the frozen golden count. Overall16538individual+346grouped;11775later-task records remain pending. Expected supplies assertions only.
- Current freeze audit PASS:366shell(including all3accepted identity files),311protected,167Python and all6native/hidapi files SHA-identical. Of479previous production entries ONLY ProviderRegistry.cs changed. Core/Tray direct+Release/AOT graphs remain WindowsAppSDK/UseWinUI-free. The494built production inputs still match after checks.
- Exact NativeAOT EXE SHA256 `CF0889EA094AD4F55FA52203428D7899E90FE0617D405A5F9F8B9EBBE531FCF9`; published hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitly use HALOBATTERY_HIDAPI_PATH pointing to the accepted patched DLL; default D:/Dev dependency and csproj were not changed.
- New native --probe --json: exit0,validJSON,4.77s,22HID interfaces,0errors,noXAMLwindows/modules,noCoreCLR/clrjit. Actual accepted reading: Flow100@Lofree: 74%, online=True. None of the eight target VID/PID pairs was present, so do not claim new-model hardware battery validation or reuse earlier headset/G502 readings.
- Probe was isolated from the older ordinary process: only the exact owned D: test app was stopped, then restored unchanged (PID51080, old EXEF0D38..., patchedDLL73216...). The new Wave2candidate ran only in headless probe and exited0. No new GUI/runtime soak was claimed. A wrapper checked stale $LASTEXITCODE after a PowerShell helper and falsely reported failure; actual Process.ExitCode/JSON receipt proves the completed successful probe. No repeated probe was run.

Evidence D:/Ai/Codex/2026-12-04/halobattery-wave2-batch1/: baseline-preservation.json, scope-final.json, dependency-boundaries.json, candidate-production.json, build/tests/publish logs, native-probe.json/native-probe-receipt.json, final-receipt.json. Full report: [phase3-wave2-batch1.md](docs/migration/phase3-wave2-batch1.md). All build/test/probe/observer tasks finished. Await new instruction; do not begin Batch2 or repeat completed builds/probes/registry cleanup.

## Historical stop - accepted runtime ownership, tray identity and BlackShark (2026-12-04)

Authority: maintainer requests a normal real-device trial and fixes for its crashes, a single HaloBattery taskbar preference entry and the correct BlackShark pictogram. These are narrow shell/transport freeze exceptions. No visual, HICON, SettingsWindow, Iconify, Python or provider protocol change; no Desktop/installed replacement, publication, Corsair or Wave2.

- **C# ownership:** Bluetooth native factory/operation/result/Close/Release are confined to one initialized MTA worker; cancellation drains actual completion before releasing the guard. No projected async-operation RCW/Completed callback reaches a finalizer in this path.
- **Native HID ownership:** new `native/hidapi/` contains the exact HIDAPI 0.15.0 Windows patch, hardware-free tests, pinned-source builder/verifier and BSD notice. `hid_write` timeout/error and `hid_close` cancel with CancelIoEx and drain completion before returning/freeing buffers, events or OVERLAPPED. No device requests, report bytes, feature-report semantics or vendor code changed.
- **Tray identity:** shared UID0x4D10/noNIF_GUID, one hidden per-device owner, application branding on ADD and unchanged actual HICON on MODIFY. Successful removal releases images immediately, reserves/rebinds the same-key HWND, caps inactive reservations at64 and ignores inactive callbacks. One persisted preference identity cannot guarantee independent saved ordering after restart/DELETE+ADD; maintainer accepted this limitation.
- **Pictograms:** Python badge_for inference is restored only in presentation; BlackShark uses headset metadata, manual overrides win. Original provider Kind/golden output and renderer stay unchanged.
- **Checks:** Release and NativeAOT0errors/0warnings/noIL2xxx/IL3xxx; .NET983passed/0failed/0skipped, all906 WLmouse-baseline cases retained plus77new. Native16passed/0failed plus2 intended upstream ownership failures; 28 export-name/ordinal pairs and KERNEL32-only dependencies match, x64/MT. Golden16726/28659 both orders remains unchanged. Earlier Python27checks were not repeated because all167 Python source SHA remain unchanged.
- **Freeze:** all479 built C# production source hashes remain identical after native preparation, all311 protected and167Python unchanged;366 frozen entries have ONLY3 authorized metadata/identity exceptions: NativeTrayHost.cs, NativeTrayShell.cs, UnifiedTrayHost.cs. Core/Tray direct+Release/AOT graphs remain WindowsAppSDK/UseWinUI-free; no CoreCLR/clrjit loaded.
- **Local migration:**28 obsolete HaloBattery preference rows were backed up and removed individually earlier, without changing global UIOrderList/other applications. Do NOT repeat cleanup. Fresh read-only check now confirms exactly 1 current HaloBattery row. This is not startup cleanup code.
- **Exact live candidate:** EXE SHA256 `F0D38E8D3E257E6807CD779904FAC7B60EDDF79C15C9774D541D65967BFA7D4C`, patched DLL SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. DLL was built by the repository recipe into hidapi-repo-repro2 and deployed only to D:/.../publish-final. D:/Dev original and a task-local rollback remain unchanged. Future publishes MUST set HALOBATTERY_HIDAPI_PATH to the reviewed patched DLL via the existing project input; do not silently reuse the original dependency. No csproj/default-environment setting changed.
- **Fresh patched-DLL probe:** exit0, validJSON, no errors; Razer BlackShark V2 Pro (2023): 21%; WLmouse Beast X Max: 71%; Flow100@Lofree: 55%. Other hardware appeared later in normal polling, so these are only fresh probe readings, not a simultaneous five-device certification.
- **OBSERVED CRASH-LIVENESS PASS:** PID 15200, 724.7s observed, 3 Settings shows / 2 closes, 3 successful event-driven trims, 43 Flyout shows. Ordinary real-provider process, no debugger, demo, run-for, report flag or verification window. The user physically reconnected BlackShark after DLL deployment; advancing native charging frames and continued UI interaction were logged. No immediate charging-triggered exit. This observed interval is not proof of indefinite stability.
- **Residual evidence limits:** the original DLL also survived720.43s in the debugger baseline, so a before/after crash-rate improvement is NOT established. Two prior Bluetooth finalizer AVs and one different XAML tracker AV remain preserved. The HIDAPI defect is reproduced by deterministic negative controls; it is not proven to be the first corrupting write in those dumps. A synthetic Settings callback took48.55s before showing (the foreground request was denied), despite the process staying alive and later completing; the original12s startup check FAILED. Do not relabel it a startup/performance PASS or modify protected Settings without new authority.

Evidence: D:/Ai/Codex/2026-12-04/halobattery-bluetooth-crash/. See [full corrective report](docs/migration/runtime-tray-regressions.md). Current exact command (do not launch a duplicate while PID15200 is running):

```powershell
& 'D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\publish-final\HaloBattery.exe' --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wlmouse\manual-profile' --verbose
```

NEXT: leave this exact candidate running for user testing; await new steering, do not start Corsair/Wave2 or repeat completed builds/cleanup.

## Historical stop - Phase 3 Wave 3 task 3 WLmouse complete (2026-12-04)

Authority: latest maintainer accepts Razer and authorizes ONLY WLmouse (116goldens). Implementation/checks complete. STOP BEFORE CORSAIR AND WAVE 2. Accepted Checkpoint2.5/Wave1/Logitech/Razer remain frozen. No installed/Desktop replacement, Git push or release.

- New WLmouseProvider ports providers/wlmouse.py with exact sourced query, four active PID gates A887/A868/A880/A881 on FFFF:0000, passive-only unknown identities, stable cable-first charging priority, single key/model, 300s offline cache, first3/every5 silent polling and immediate topology-change recovery. Registry statically admits WLmouse after Razer and before Bluetooth; no reflection/new dependencies. Authoritative cfgmgr32 absence of36A7 means zero HIDAPI operations.
- Existing transport report caps take priority; a new local injectable Windows metadata facade uses CreateFile desiredaccess0/HidD_GetPreparsedData/HidP_GetCaps only after a candidate opens, with SafeFileHandle and preparsed finally cleanup. Feature65 skips invalid64retry; input0 suppresses passive reads. Legacy unavailable caps retain65/64. Every acquired data handle closes on result/error/cancel; no persistent device handle. Shared transport and previous provider logic unchanged.
- Final Release 0errors/0warnings; full .NET906passed/0failed/0skipped, all868baseline cases retained +38new by discovery-name multiset. Python20+7PASS. NativeAOT0errors/0warnings/noIL2xxx/IL3xxx; Core/Tray direct+Release/AOT assets noAppSDK/UseWinUI. NoCoreCLR/clrjit. All366frozen/311protected/167Python/687existing source-resource-test SHA unchanged. Existing registry tests only incorporate newly admitted WLmouse.
- Golden16726/28659 (58.36%) unique forward+reverse: prior16610+WLmouse116 =53parse_feature+6parse_heartbeat+22is_receiver+1legacyread+34poll.12complete source scenarios independently reconstruct state/clocks/enumeration/I/O; Expectedonlyassertions. Global16402individual+324group;11933laterpending. Nullusage never coerced to0. Unit tests cover20simulatedlong-idlecycles/retirement, featureonlysleepwake, backoff, cable removal/recovery, zero/cache300boundary, errors/cancel/gates/absentVID.
- Exact NativeAOT SHA16C0B03A5AA877DCB59720F92EF323F7C4C23640473B0FB3DC3C73AA8D3AE2F1. Native --probe --json exit0/0.82s/validJSON/22HID/0errors/noXAML module/appwindow. WLMOUSE BEAST MAX8K RECEIVER36A7:A880 has7collections; interface2FFFF:0000 replied00a100020200830047000000 => WLmouseBeastXMax71%, online/notcharging, stablekeywlmouse. BlackSharkV2Pro2023 22% andFlow100@Lofree64% alsoonline.046D:C547presentbutnoLogitechbatterystatus. This new successful headset response does not rewrite previous Razer no-reply evidence. Actual cable removal/long endurance/all models not hardwaretested. Staticdiagnosticversion2.0.0-wave1unchanged: identifycandidatebySHA/path.

Exact manual probe:

    & 'D:\Ai\Codex\2026-12-04\halobattery-wlmouse\publish-wlmouse\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wlmouse\probe-profile' --timeout 60

Normal isolated-profile tray command (not newly launched):

    & 'D:\Ai\Codex\2026-12-04\halobattery-wlmouse\publish-wlmouse\HaloBattery.exe' --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wlmouse\manual-profile'

Evidence D:/Ai/Codex/2026-12-04/halobattery-wlmouse/; final-receipt.json, final-source-manifest.json, candidate-production-before.json, frozen-scope.json, dependency-boundaries.json, baseline-preservation.json, golden-coverage.json, native-probe.json/native-probe-receipt.json, logs/TRX and ACTIVE-HANDOFF.md. Full report docs/migration/phase3-wlmouse.md. All operations completed; probe exited0, no new preview left running, accepted oldDemo/installed/Desktop untouched. No new UI/RAM/Explorer checks needed. NOTHING REQUIRED PENDING. Await new instruction; do not resume Corsair/Wave2 or repeat completed builds/probes.

## Historical stop - Phase 3 Wave 3 task 2 Razer complete (2026-12-04)

Authority: maintainer attachment 77a4add0-b59e-4d40-855f-28e79d6a03a9 accepts Logitech and authorizes ONLY the nine-module Razer cluster. Implementation and required checks are complete. STOP BEFORE WLMOUSE; no Wave 2 or further vendor task without a new instruction. Checkpoint 2.5, Wave 1 and Logitech stay accepted. No push, Desktop/installed-app replacement or visual change.

- Nine Python modules ported: RazerProvider owns PA BlacksharkProtocol, Blackshark2020Protocol and persistent/push BlacksharkV3Protocol; concrete Barracuda, BarracudaX, BlackSharkMtk, BlackSharkV3X and KrakenV4 remain separate. Registry explicitly admits six concrete Razer providers in __init__.py order. No helper pollers, reflection or new dependencies. Authoritative cfgmgr32 absence of VID 1532 produces zero HIDAPI calls for the entire cluster.
- Source bytes, PID/collection gates, generic 90-byte frame plus report ID, PA/2020/V3/Airoha/MTK/V3X routing, source retry budgets, charging knowledge and caches are preserved. All 89 generic PID/name/TID entries match Python. As explicitly required, cancellation/error cleanup makes one best-effort sourced remote-off/local restore after an accepted or ambiguous remote-on, including before reopen/close; no extra query or retry. Explicit negative refusal alone does not arm restoration. This narrowly extends Python's unprotected PA exception paths; ordinary golden I/O stays identical. Failed restoration is diagnosed, not guaranteed.
- Compatibility TODO(v2-behavior): MTK/Kraken short checksum indexing retains Python's IndexError behavior for structurally matching truncated payloads; do not silently harden it during a parity port. Barracuda X report-length metadata stays in a local typed candidate overload; current native HIDAPI lacks those enumeration fields and uses Python's same first-vendor fallback. No Wave 1 transport edit. Existing 2020 parent ChargingKnown default is preserved even when approximate text says unknown.
- Final Release build 0 errors / 0 warnings; full .NET 868 passed / 0 failed / 0 skipped; all 715 baseline cases retained and 153 new (discovery-name multiset). Python20 + 7PASS. Final NativeAOT publish 0 errors / 0 warnings/noIL2xxx/IL3xxx; Core/Tray project and Release/AOT transitive assets have no AppSDK/UseWinUI. All 366 frozen / 311 protected / 167 Python / 459 existing source entries SHA-identical. Old registry test expectations only incorporate newly admitted providers.
- Golden 16610 / 28659 unique, forward and reverse: previous 13569 + Razer 3041 (razer744,blackshark39,blackshark2020 1551,blackshark_v3 261,barracuda42,barracuda_x120,blackshark_mtk50,blackshark_v3x160,kraken_v4 74). Overall 16320 individual + 290 group; 12049 later pending. All named source scenario assertions execute independently of Expected. The 2020 three-poll fixture has a recorded oracle only for ordinal 1; index.rejected_calls proves later failure/recovery logging introduced a real-clock dependency and was excluded by the exporter. All three source outcomes are still asserted, not filtered to match Expected.
- Final exact NativeAOT SHA256: 99126F61A0CCCBFC34156253519BEEDA76781567DA8ACA208C383556104D9721. An initial publish started before the final V3 empty-read cancellation check; its log is retained separately and the final candidate was republished afterward. No further production changes. Native --probe --json exit 0 / 1.24 s / valid JSON / 22 HID / 0 errors / no XAML module or app window/noCoreCLR/clrjit. Flow100@Lofree: 65%. Receiver 1532:0555 is present with two interfaces; PA ff00:0001 opens, but its three battery attempts return no reply. No BlackShark battery status was accepted. Receiver 046D:C547 is also present but no G502 battery status was accepted. Do not claim real headset/G502 battery validation or infer their powered state.

Exact manual probe:

    & 'D:\Ai\Codex\2026-12-04\halobattery-razer\publish-razer\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-razer\probe-profile' --timeout 60

Evidence: D:/Ai/Codex/2026-12-04/halobattery-razer/. final-receipt.json, final-source-manifest.json, frozen-scope.json, dependency-boundaries.json, baseline-preservation.json, golden-coverage.json, native-probe.json and native-probe-receipt.json. Full report docs/migration/phase3-razer.md. All owned build/test/probe tasks finished and the probe exited normally. No new preview left running; old accepted Demo and Desktop/installed copy untouched. Stop before WLmouse and await new user steering; do not repeat finished checks or historical memory work without a concrete reason.

## Historical stop - Phase 3 Wave 3 task 1 Logitech complete (2026-12-04)

The maintainer reordered the plan to Logitech, Razer and WLmouse before Wave 2, but authorized ONLY Logitech in this task. All three Logitech modules are complete. STOP BEFORE RAZER. Do not start Razer, WLmouse or Wave 2 without a new instruction. Checkpoint 2.5 and Wave 1 remain accepted.

- Exact Python protocol/state parity in LogitechProvider/LogitechHidppChannel, LogitechCenturionProvider and LogitechG435RtkProvider. Static ProviderRegistry admission follows __init__.py: bluetooth, xinput, logitech, logitech_g435_rtk, logitech_centurion, playstation, 8bitdo, nintendo, phone_link. Existing Wave 1 logic is untouched. The shared cfgmgr32/HidEnumerationCache skips all three without HIDAPI calls when Logitech VID is authoritatively absent.
- PRO X3 Centurion remains diagnostic-only/release-held in normal Poll; PRO X2 remains admitted. Diagnostic target/caps/acknowledgement/request limits are tested separately. The hypothetical Python test that widens the X3 gate executes its captured X2 protocol below that altered fixture gate, without changing production admission. G435 retains PA/bootloader cleanup, EXIT retry and monotonic 900-second completed-session floor. Failed hardware restoration is diagnosed, not magically guaranteed or hidden by a new safety protocol.
- Release build 0 errors/0 warnings; 715 tests passed, 0 failed/0 skipped. All 610 baseline cases retained by discovery-name multiset (two truncated theory display names are duplicates); 105 new cases. Python build/settings 20 + 7 passed. NativeAOT publish 0 errors/0 warnings, including no IL2xxx/IL3xxx; Core/Tray project and transitive assets remain free of WindowsAppSDK/UseWinUI.
- Unique golden coverage 13569/28659, forward and reverse: previous Wave 1: 6409 plus Logitech 7160 (5414 HID++, 1686 Centurion, 60 G435). Overall 13377 individual + 192 independently reconstructed group observations; 15090 later-wave records remain pending. Expected output is only used for assertions. No golden/Python files were edited.
- SHA audit PASS: all 366 frozen, 311 protected, 167 Python and 455 existing source/resource entries unchanged. New provider files/registry are separate; HICON, shell, Settings, Iconify, click/filter/Explorer/keepalive/MemoryTrimmer were not modified.
- Exact NativeAOT executable SHA256 2088BCA693A6DB0DE2299BA0FD650AE6E1CA172D6ECCA06FBD0DB8AFCB7E7D4C. Live headless probe exit 0/valid JSON/22 HID interfaces/0 errors; Flow100@Lofree: 69%. Six interfaces of receiver 046D:C547 are present, including FF00:0001/0002, but G502 X Plus did not yield an accepted battery status in this run. Do not claim real G502 battery validation. No XAML module/app window or CoreCLR/clrjit loaded; native theme/IME helpers and host bootstrap DLL are not XAML initialization.

Current exact manual headless command:

    & 'D:\Ai\Codex\2026-12-04\halobattery-logitech\publish-logitech\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-logitech\probe-profile' --timeout 60

Evidence: D:/Ai/Codex/2026-12-04/halobattery-logitech/. final-receipt.json, frozen-scope.json, baseline-preservation.json, golden-coverage.json, dependency-boundaries.json, final-source-manifest.json, native-probe.json and native-probe-receipt.json. Full report: docs/migration/phase3-logitech.md. All owned build/probe/test operations finished; the new probe exited 0 and no new preview is left running. Desktop/installed app and the older accepted Demo were not replaced/restarted. No Git publication or Wave 2/Razer/WLmouse work. Next action is ONLY a new maintainer instruction; do not repeat completed checks without new evidence.

## Historical stop - Phase 3 Wave 1 complete (2026-12-04)

Authority: maintainer attachment 3c8fc4aa-1e5e-404e-bfa6-989b72f74a9e/Pasted text.txt accepts HUMAN CHECKPOINT 2.5 and authorizes ONLY Wave 1. Wave 1 is complete. STOP; do not start Wave 2 or Phase 4 without new instructions. No commit/push/release, Desktop replacement, installed-app replacement or Python edits.

- Final exact source: Core contracts/static registry/HID cache, OS Bluetooth+background watcher, XInput/WGI and five sourced HID helpers, 8BitDo/Nintendo/PlayStation/Phone Link. Runtime registry is integrated in normal tray and headless probe. PS full-mode revocation is immediate; provider-set hot reconfiguration remains Phase 4. Core/Tray remain free of Windows App SDK/UseWinUI; all new JSON/native boundaries are NativeAOT safe.
- Accepted shell freeze remains: all UI/HICON, GPU surfaces/materials/frames/grain/shadows/12DIPgap/WorkArea, card/menu layout/timeline/InputSwitcher, immediate clicks/keepalive, NativeTrayHost/RestoreShell/Explorer recovery and MemoryTrimmer. 366 current frozen entries and311 protected entries SHA-identical,167 Python sources unchanged. The older276 baseline retains only the pre-existing accepted capture-call rename. No visual API/file was edited.
- Final build0warnings/0errors; tests610passed0failed0skipped; all505baseline names retained and105new tests. Python20+7PASS. Unique golden6409/28659: individual6240/group169, forward+reverse pass; later22250 explicitly pending. Per-module counts/plan in MIGRATION_STATUS.md, golden-coverage.json and docs/migration/phase3-wave1.md.
- Final NativeAOT0warnings/errors, no IL2xxx/IL3xxx; EXE SHA256 AED8E5B9206171AB87DA74A5550B9D5D22F95F8B8A457C1CCDD3328BB0E36CDD. hidapi0.15x64 is pinned and included. Native--probe--json exit0/validJSON/22HID/1Flow100@Lofree71%/0errors, noCoreCLR/clrjit/XAMLmodules. Normal isolated-profile tray run sameEXEhash, realdeviceicon, hiddenkeepalive, noerrors, Exit0. No physicalcontroller/PhoneLink hardware claim. The run-for diagnostic is NOT a passiveRAMtest; no historical10minsoak/Explorer restart was repeated.
- Bluetooth background source owns a long-lived provider lease with worker cancellation/epochs, shared underlying native guard, boundedinitial publication, explicitFreshKeys andpresentation-onlyexpiry. 2s nativeconnectionchecks never dispatch a periodicUItick; grace expiry neither invents history nor resets circuit. Complete read-only cross-component review found no remaining blocker.
- The original Windows theme/IME HWND and static-animation-zero proof audit false positives were reclassified explicitly with original receipts retained. Final exactcandidate ran after the final transport class-file split and both receipts match its new SHA; do not rerun them absent new source/behavior or user request.

Current validated executable:

    & 'D:\Ai\Codex\2026-12-04\halobattery-wave1\publish-wave1\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wave1\probe-profile' --timeout 60

All measurement/build/input-driving tasks finished; temporary normal candidate exited0. The earlier accepted Demo in halobattery-idle-final was not replaced or restarted. Evidence root D:/Ai/Codex/2026-12-04/halobattery-wave1/; ACTIVE-HANDOFF.md and final-receipt.json hold the final state. Next action is ONLY a new maintainer instruction. Proposed next waves are documentation, not authorization.

## Historical stop - residual idle work and build isolation (2026-12-04)

Authority: maintainer asks to finish residual Working Set growth and fix the two failed checks, autonomously, without visual changes. Source and exact native preview are validated. Phase 3, publication and Desktop replacement remain unauthorized. Absolute zero WS growth immediately after startup trim is NOT claimed; see measured limits below.

- Root cause traced to our own process: process-only WS Watch and local symbols identified unchanged WM_SETTINGCHANGE -> Draw/Skia/HICON recreation. RefreshVisuals unconditionally defeated RestoreShell's equal-state fast path. RestoreShell now reuses correct icons when pixel size/theme and registration are unchanged. NativeTrayHost also compares fresh taskbar HWND/monitor/DPI/physical size/system+app theme before forwarding settings/display changes. Null/error/missing registration remain conservative; WM_DPICHANGED and TaskbarCreated always forward and invalidate observation. Four stateful native-window tests cover these routes. Real power/USB subscriptions remain; unused raw power/device messages no longer wake XAML. No frame-path, renderer or visual constants changed.
- Exact live no-op regression PASS: 100 checked synchronous own-HWND messages -> ignored 100, UI dispatch 0, static render 0, animation republication 0; native frames continue. Actual Explorer restart PASS:3/3 icons and advancing successful frames, same app/native thread, no icon clicks/app restart. Do NOT repeat these completed checks absent a new behavior change.
- Two former failures are genuinely fixed: normal Release and explicit Debug opt-out exclude the entire WGC/D3D implementation in FixtureWindowCapture.cs. A 15-line compile-time WindowCapture bridge delegates only in verification builds; shipping explicitly rejects capture. Assertions now inspect actual implementation among Compile inputs. Four diagnostic capture-call names changed; no visual code changed. Two explicit JsonNode casts preserve history JSON while eliminating NativeAOT reflection warnings.
- Build 0 warnings/0 errors; .NET 505 passed/0 failed/0 skipped; Python 20 + 7 passed/0 failed/0 skipped. Final NativeAOT publish 0 warnings/0 errors, offline locked dependencies and existing D: toolchain. Core and Tray have no Microsoft.WindowsAppSDK/UseWinUI, including transitive graph. Use direct UI-project publish with host-local defaults; do not globally pass RID/PublishAot/SelfContained to libraries.
- Exact ordinary Demo lifecycle 6/6 PASS, no verification Window; parent-observed Exit 0. Menu/day/Settings closure retain the approved cancellable event-only trim. Forced-GC minute: WS 6.88 -> 11.14 MiB, Private Bytes 147.66 -> 147.61 MiB, retained GC 1.531 -> 1.398 MiB; GDI 316/USER 133 constant, handles 983 -> 980, UI ticks 1 flat / dispatches 0 flat, successful native frames 383 -> 2161, measured managed frame allocation 0. Forced GC touches resident pages and is not the passive memory control.
- Visual scope PASS: all 311 protected entries unchanged; 276 task-frozen entries differ only by a TrayContextMenu diagnostic capture-call rename (reversing that exact token yields original SHA). HICON, card/menu appearance, fonts/materials/animations, timeline/InputSwitcher/keepalive, SettingsWindow and Iconify remain unchanged.
- Running exact NativeAOT preview PID 22408, SHA-256 A4D97FBD8CB516E9A1CE1110BFCE701FCCB5E914C9484A0FD2F1F250FF25AEFF, path below. No CoreCLR/clrjit. HIDAPI x64 dependency was copied from the already-pinned D: source after the idle sample; its SHA is verified, no native hardware probe newly claimed. No installs on C:, no Git/remote operations, no Desktop/installed-app replacement.

External-only 600-second native Release control, after its single normal startup trim. No QA token, test Window, target GC, WS Watch, extra trim, module enumeration or UI actions during sampling. Total WS 1.41 -> 15.59 MiB; Private Bytes 146.68 -> 146.30 MiB. Between seconds 360 and 600, WS range 15.00..15.59 MiB. At 600: private WS 5.78, currently shared WS 9.79, shareable-but-not-currently-shared WS 0.00 MiB. Sharing counts are PSAPI flags, not a claim that all shareable pages are physically shared. UI cycle count 667007742 -> 667757204. This is measured page repopulation and a bounded observed late interval, NOT proof of indefinitely flat WS or literally zero increase from immediately after EmptyWorkingSet. No periodic trimming/quota or artificial prewarming was introduced.

| Seconds | Working Set MiB | Private Bytes MiB | Private WS MiB | Currently shared WS MiB | Handles | GDI | USER |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 0 | 1.41 | 146.68 | 0.56 | 0.84 | 998 | 316 | 132 |
| 60 | 5.79 | 146.50 | 2.45 | 3.32 | 995 | 316 | 132 |
| 180 | 8.45 | 146.30 | 3.99 | 4.44 | 983 | 316 | 132 |
| 300 | 12.45 | 146.29 | 4.89 | 7.52 | 976 | 316 | 131 |
| 360 | 15.02 | 146.43 | 5.69 | 9.31 | 994 | 316 | 132 |
| 480 | 15.00 | 146.29 | 5.65 | 9.32 | 982 | 316 | 131 |
| 600 | 15.59 | 146.30 | 5.78 | 9.79 | 978 | 316 | 131 |

Evidence root: D:/Ai/Codex/2026-12-04/halobattery-idle-final/. Final memory metrics-plain-long.json/csv; identity metrics-plain-identity.json; noop-broadcasts-regression.json; metrics-explorer.json; metrics-live-lifecycle.json; metrics-live-trims.json; scope-final.json; payload-final.json; build-metrics-dedup.log; tests-metrics-dedup.log; publish-metrics-dedup.log; python-build-metrics-dedup.log; python-native-metrics-dedup.log. Prior control plain-native-long.json is pre-fix WS1.45->19.34MiB/Private147.48->147.34 and must not be relabelled stable. WPR kernel access was denied by Windows, not approval review; no recording remains. Old process-only fault tracking ended with that old process and is absent from the current preview.

Next step: STOP at repeat HUMAN CHECKPOINT 2.5. No sampler, captures or input driving remain. Leave this exact plain Demo running. Retain the stated absolute-WS limitation; do not restart completed measurements or start provider migration automatically.

Manual launch after exiting the running Demo:

    & 'D:\Ai\Codex\2026-12-04\halobattery-idle-final\publish-final\HaloBattery.exe' --demo-tray --verbose

## Historical stop - native tray animation, Explorer recovery and process identity (2026-12-03)

STOP at repeat HUMAN CHECKPOINT 2.5. Phase 3 remains gated. Authority: maintainer attachment `9f9aa7cb-5521-47a7-9371-d2d6d3b1c591/Pasted text.txt`. Only idle animation/resource handling, Explorer recovery and executable identity were changed. The accepted card/menu appearance, timeline now-8h .. now+16h with marker at the first third, InputSwitcher lifetime fix, immediate click policy and hidden 1x1 keepalive are frozen.

- Native animation: `NativeTrayHost` owns the tray HWND, Shell registration and a Win32 message pump on a separate STA thread. WM_TIMER selects from the unchanged, warmed 90-frame HICON set. SafeHandle leases retain those exact handles until replacement/removal; the frame path does not render, copy icons, allocate managed objects or dispatch to XAML. Native mouse-move/tooltip notifications with no presentation action are filtered before UI dispatch. Genuine clicks capture GetMessageTime on the native thread before asynchronous UI forwarding, preserving the existing click classifier.
- Memory result is PARTIAL, not an absolute-stability PASS. Before: UI timer ticks 425 -> 2464 in 60 seconds. Final instrumented run: UI ticks 1 -> 1, UI message dispatches 0 -> 0, 1796 successful frame updates and 0 measured managed bytes per frame. Private Bytes, retained managed heap and GDI/USER counts do not show sustained growth in the measured interval. Working Set still repopulates after EmptyWorkingSet. The required full-GC series is WS 14.51 -> 26.07 MiB; a separate plain process WITHOUT QA channel, target GC or test window is WS 10.34 -> 15.85 MiB, Private 152.78 -> 152.52 MiB, GDI 316/USER 132 constant, handles 1053 -> 1045. Its UI-thread CPU time is unchanged for the entire minute. This does not satisfy literal zero WS/handle delta. Page residency without matching retained allocation growth is supported; an exact per-module attribution of the remaining WS page-in is NOT established. See MIGRATION_STATUS.md for the requested before/after table.
- Trimming remains event-driven, cancellable and debounced by 12 seconds after startup/UI close. A second aggressive compacting collection follows finalizers, with reopen cancellation checked before collection/native trim. No recurring trim timer or working-set quota was added. Actual menu/card/Settings closure each produced a separate successful trim (WS immediately after trim 9.09/8.64/6.79 MiB). This is residency reduction, not a claim that private allocation returns to startup after Settings.
- Explorer root cause was reproduced BEFORE the fix: the charging GUID was re-added before delayed TaskbarCreated; clearing only the manager's registration set made subsequent NIM_ADD fail forever for that existing GUID. Old UI ticks were still advancing, so this reproduction does NOT prove a stopped UI timer. Recovery now deletes desired GUIDs before clearing local state, retries clean Delete/Add after an unknown-registration Add failure, invalidates the last frame and explicitly restarts the native timer. After 20 fast attempts it continues at a one-second backoff, with error codes logged; there is no permanent cutoff.
- Final actual explorer.exe restart PASS, without icon input or application restart: all three NIM_ADD/SETVERSION succeed, then NIM_MODIFY=True with frame indices 75,15,45,76,16,46. Process/native-thread identities are unchanged and registered icons remain 3/3. Do not repeat this completed disruptive check without new evidence.
- Default UI output/PE identity is HaloBattery.exe / HaloBattery, RootNamespace remains HaloBattery.Settings. Legacy Python companion publishing explicitly uses the UI-only `HaloBatteryHostAssemblyName=HaloBattery.Settings` override; do not globally override AssemblyName or rename Core/Tray. Final binary hashes and live process identity are in scope-identity-final.json.
- Final Release build: 0 warnings / 0 errors. Final .NET tests: 500 passed / 0 failed / 0 skipped. Supplemental Python build-compatibility subset: 25 passed / 2 failed of 27. Both failures expose existing FixtureWindowCapture.cs inclusion in ordinary Release/debug-opt-out builds; current frozen demo/menu checks depend on this helper. Assertions were not weakened. Packaging/QA isolation remains debt, not a green check. These are not new passing tests to rerun without a relevant change.
- Exact final candidate passed the plain --demo-tray lifecycle with NO verification Window: card -> RMB/menu, card Esc, real double click -> visible Settings/no card, Settings close, menu Settings close, card reopen/retire. All six steps leave the process alive. Actual menu Exit returns code 0. Physical taskbar clicks were needed for Explorer foreground grants; other actions used owned HWND messages/same handlers. The earlier synthetic-foreground failure is retained, not relabelled PASS.
- Scope: all 276 task-frozen files and all 311 protected HICON/Settings/Iconify entries are SHA-identical to their baselines (manifests overlap). Core AND Tray csproj/transitive assets contain no Microsoft.WindowsAppSDK or UseWinUI. No new dependencies/C: installations, Python product changes, Desktop replacement, installed-copy update, commit, push, release or Phase 3.
- Evidence: `D:/Ai/Codex/2026-12-03/halobattery-native-idle/`: before-memory.csv, verified-forced-memory.csv, plain-final-memory.csv/json, before-explorer.json, verified-explorer.json, runtime-lifecycle.json, ui-close-trims.json, scope-identity-final.json, build-runtime-final2.log, tests-runtime-final2.log and tests-build-compatibility.log. Prior failed/interfered receipts are preserved. No capture, sampler or UI-driving operation remains running.
- Current preview is the same final executable, launched directly from D: with only --demo-tray --verbose and no QA token/window. PID 15212 at final verification; process name, PE Description and Product all HaloBattery. The older verified runtime exited through Exit0. Existing Desktop/installed copies were not changed.

Current manual launch (close the already-running Demo through Exit before starting another):
```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
& 'D:\Ai\Codex\2026-12-03\halobattery-shell-stability\build\bin\HaloBattery.Settings\x64\Release\net10.0-windows10.0.19041.0\win-x64\HaloBattery.exe' --demo-tray --verbose
```

Exact next step: await repeat HUMAN CHECKPOINT 2.5 feedback on the current preview. Do not call all memory criteria PASS: residual WS residency growth and the two existing Python harness-isolation failures remain explicit limitations. Do not resume Phase 3, rejected visual experiments, completed Explorer/capture tests or publication without authorization/new evidence.

## Historical stop - language picker lifetime and corrected timeline (2026-12-03)

STOP at repeat HUMAN CHECKPOINT 2.5. Phase 3 remains gated. The maintainer's four physical language-panel reproductions failed earlier fixes; those recordings are preserved and are not converted into passes. The final change below has now passed a reproducing ordinary-mouse A/B test and the plain-demo lifecycle regression. Accepted materials, typography, geometry, animations, HICON, Settings and keepalive remain frozen.

- Timeline: the marker is now fixed at the FIRST third (98/294 DIP), not the rejected right-hand 2/3. The current HH:mm label is centered directly beneath it. The other ticks are elapsed -6h, +6h and +12h relative to now; positions are 1/12, 1/3, 7/12, 5/6. TimelineSnapshot covers exactly now-8h .. now+16h in 48 half-hour bins. History/forecast share these coordinates, previous-day history is retained, gaps are not invented, and the calendar Snapshot/DST compatibility is unchanged. The three percentage lines reference the same frame brush and thickness. Real chart capture/diagnostics in verification8 and earlier verification3/4/7 pass.
- Reproduced focus defect: the former semantic UIA Invoke test bypassed the failure. A PMv2-aware native mouse probe using fresh UIA button bounds reproduces the real Shell down/up sequence: InputSwitcher appears, then disappears when our input-host HWND/island is destroyed after the 167ms dismissal. Its GW_OWNER is zero, so foreign ownership is not claimed. Windows can deliberately keep the original input host as actual foreground while raising a picker foreground event; forcing foreground or clearing keyboard focus did not solve this and those experiments have been removed. The closed Shell implementation is not claimed reverse-engineered.
- Fix: ordinary automatic dismissal still fades/hides the entire card as before and retires its external Acrylic link/composition resources on the UI thread. Only final Window.Close waits while the exact already-observed Explorer InputSwitcher HWND is visible. This is one temporary input-host lease, not a reusable warm-card cache. A PID/thread-scoped WinEvent hook subscribes before the visibility recheck, then releases on that picker's Hide/Destroy/Cloak. There is no polling or forced focus transfer. Explicit new card/menu, Settings and Exit cancel the lease, including cancellation before its queued creation. The hidden input host can live as long as the user keeps the language picker open; full retained-tree RAM during that interval was not benchmarked.
- Cleanup safety: own external backdrop retires before native Close, but the focused XAML tree remains intact until WinUI prepares shutdown. Window/AppWindow getters are never used after base.Close. An earlier timeline6 experiment violated this and crashed 0xC0000005; its receipt is preserved. Final timeline10 closes normally. Hook-creation failure falls back to normal cleanup rather than leaving a permanently faulted retirement. Failed native unhook keeps an inert callback strongly rooted and disables subsequent leases; normal release leaves zero hooks. An independent read-only review found no remaining substantial blocker in this path.
- Final build: `dotnet build HaloBattery.sln --configuration Release` = 0 warnings / 0 errors. Final tests: `dotnet test HaloBattery.sln --no-build --configuration Release` = 492 passed / 0 failed / 0 skipped. The latest changes are UI lifetime code; no tests were removed, skipped or weakened.
- Exact ordinary-mouse evidence: physical-dpi-before on timeline8 reproduces panel disappearance; physical-retirement on timeline9 survives; physical-final2 on final timeline10 survives all 333 samples over at least 5 seconds. After a normal second click on the language button: OwnedDays=0, RetiringDays=0, InputSwitchRetirementHooks=0 and all dismiss hooks/subscribers=0. During the picker: exactly one hidden retiring card and one scoped hook. The earlier wrong-DPI miss and manual-interference receipts remain failures/inconclusive, not passes. The probe observes concurrent non-injected button input, aborts without consuming it, supports Escape, and restores the pointer when uninterrupted; it does not type or change language settings.
- Final plain `--demo-tray --verbose`, without a verification Window: all six lifecycle checks PASS (card -> RMB menu, card Esc, double-click -> visible Settings/no card, Settings close, menu Settings close, card reopen/retire after Settings). The actual menu Exit keyboard route returns code 0. These lifecycle checks use native messages to owned HWNDs/same handlers; they do not claim a fresh physical foreground-grant test. The separate language A/B uses ordinary mouse input.
- Scope: all 311 protected HICON/Settings/Iconify files match their task baseline SHA-256. Seven frozen appearance/menu/click/keepalive files match; ShellAnimatedSurface differs only for two-stage resource cleanup, not its visual constants. Current Core AND Tray project/transitive assets contain no Microsoft.WindowsAppSDK/UseWinUI. No installation, Python edits, commit, push, Desktop replacement, release or Phase 3. Real OS DPI changes/Explorer restart and long-run RAM remain separately unverified; do not silently reuse old results as new verification.
- Evidence: `D:/Ai/Codex/2026-12-03/halobattery-timeline/` contains build-language-final.log, tests-language-final.log, language-lifecycle.json, scope-language-final.json, preview-final.json and all earlier recordings. `language-focus/physical-final2/result.json`, physical-final2-held.json and physical-final2-released.json record the actual picker/lease lifecycle. Final verified runtime timeline10 exited 0; fresh timeline11 is running, PID recorded in timeline11.pid, no visible card/menu/Settings and zero hooks at preview-final.json. It has only the hidden 1x1 nonTOPMOST keepalive. No action recorder remains running.

Current manual launch:
```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
& 'D:\Ai\Codex\2026-12-03\halobattery-shell-stability\build\bin\HaloBattery.Settings\x64\Release\net10.0-windows10.0.19041.0\win-x64\HaloBattery.Settings.exe' --demo-tray --verbose
```

Exact next step: await maintainer repeat HUMAN CHECKPOINT 2.5 feedback on the already-running timeline11 preview. Do not restart completed captures/tests or resume visual experiments/provider waves without new evidence or authorization.

## Historical stop - previous appearance restored (2026-12-03)

Latest maintainer rejected the resource-derived material/shadow experiment and explicitly requested the appearance from the previous launch. The live10 appearance is restored: calibrated DesktopAcrylic dark tint/luminosity .55/.94, light .30/.90, one manual28DIP shadow at Y8, NO added resource overlay. The preceding live10 frame #66757575 at1DIP, radius8 and SDK256px grain opacity.02 remain. `visual-rollback-check.json` compares actual runtime properties against that launch. Extracted InputSwitcher XAML and failed/limited capability probes remain evidence, NOT approved visual replacements. Do not retry material/ThemeShadow changes without new instruction.

- Behavior fixes retained: deepest-active-HWND hover reconciliation and validated200ms grace; immutable activation snapshots; event-driven outside/focus dismissal including preparation; stationary WorkArea visual/native input clip. Shared actual taskbar gap12DIP. Prior completed tests are not rerun without reason.
- Native lifecycle changes retained: WM_SETTINGCHANGE/WM_DISPLAYCHANGE invalidate Shell metrics, missing Explorer does not overwrite last valid DPI, finite20attempt recovery on existing Tick only, phase/timer/registration reset after TaskbarCreated. New unit regressions pass; actual OS DPI changes/Explorer restart have NOT been rerun and permanent animation-stop root cause is not claimed proven. HICON renderer unchanged.
- Build `dotnet build HaloBattery.sln --configuration Release`:0errors/0warnings. Test `dotnet test HaloBattery.sln --no-build --configuration Release`:476passed/0failed/0skipped. A real scheduler lease-race test was corrected without weakening assertions; original failed receipt retained. No dependency installations or C: build output.
- Actual desktop taskbar-strip capture:12entry/exit samples had0changedpixels in `final-taskbar-pixels.json`. This was captured before the final appearance rollback; the same clipping/animation code is unchanged by that rollback. Actual hover regression6checks and20outside/preparation cycles plus foreground dismiss previously passed; synthetic logical input is explicitly labelled. New final native-toggle/Settings lifecycle resumption is still pending; do not treat historical receipts as a new complete pass.
- Test-only explicit nonce probes can show a nonactivating material sample to avoid interfering with the user's foreground. This does not certify genuine Explorer foreground activation. Resource QI/direct-XAML tests and rejected experiment captures are preserved with their limitations.
- Active local preview: `D:/Ai/Codex/2026-12-03/halobattery-shell-stability/build/bin/HaloBattery.Settings/x64/Release/net10.0-windows10.0.19041.0/win-x64/HaloBattery.Settings.exe --demo-tray --verbose`, launcher live12, PID53760 at verification. Other owned live8/live9/live10/live11 copies closed by Exit0; own capture menu closed, transient hook subscribers0.
- Evidence: `D:/Ai/Codex/2026-12-03/halobattery-shell-stability/` build-visual-rollback.log,tests-visual-rollback.log,visual-rollback-check.json,rollback-preview.json,rollback-preview-clean.json,final-taskbar-pixels.json,ACTIVE-HANDOFF.md; `D:/Ai/Codex/2026-12-03/halobattery-shell-resources/` contains resource provenance. No commit/push/Desktop replacement/Phase3.
- STOP at repeat HUMAN CHECKPOINT2.5. Exact next action: await maintainer appearance feedback on restored preview; if continuing behavior checks, resume outstanding lifecycle steps rather than replaying20completedcycles. Do not silently resume rejected visual experiment.


## Historical stop - unified GPU shell, calibrated material (2026-12-03)

Authority: maintainer attachment `7cf0ed43-8cb1-4df8-8fab-07c12efe95ea/Pasted text.txt`, followed by the explicit choice to PRESERVE the common GPU shadow/animation and calibrate WinUI material. This supersedes historical Tk/material freezes below only for the common outer shell and replacement menu. Stop at repeat HUMAN CHECKPOINT 2.5. No Phase 3 or push.

- Both card and custom borderless WinUI menu levels now use ShellAnimatedSurface + QuickSettingsBackdrop. No stock MenuFlyout or Tcl/Tk runtime. Source layout/typography/menu order/rename controls are retained in the custom renderer. Root: 36 DIP + opacity over 250 ms, cubic(0,0,0,1); close 167 ms, cubic(1,0,1,1). Submenus fade without translation. Radius8, shared contour dark#33FFFFFF/light#26000000 at exactly1physicalpx, including menu dividers. Common transparent padding80DIP. Real visible taskbar gap12DIP (15px at125%).
- Actual Composition.DropShadow attached below material/content: blur28DIP, offset(0,8,0), opacity1, rounded8DIP alpha mask; dark#66000000/light#4D000000. Mask/sprite/surface resources are released on the UI thread, alongside the owned external backdrop link. No native full-window frame/shadow or acrylic-filled padding. Card interior/layout/fonts/Lucide/chart/tooltip timings and lifecycle methods preserved.
- Material is DesktopAcrylicKind.Base: DARK Tint/Fallback#FF202020, TintOpacity0.55, LuminosityOpacity0.94; LIGHT Tint/Fallback#FFF3F3F3, TintOpacity0.30, LuminosityOpacity0.90. SAME class/settings per theme for card and menu. Inactive surface keeps IsInputActive=true. These are calibrated WinUI values, NOT the literal SWCA shader. Maintainer explicitly chose this tradeoff. Literal old reference ACCENT_POLICY(4,2,0x99202020/0x99F3F3F3,0) was temporarily applied to the SAME HWND/desktop for calibration; only the panel interior was compared, since the native accent fills padded HWND bounds. Before/after reference captures had zero drift on the sampled strips. Best tested RGB MAE on this background: dark1.427/255, light1.764/255. This is a bounded visual comparison on the current Windows/wallpaper, not universal pixel equivalence. Temporary native material and QI experiment code archived on D: and removed from source.
- Menu review additionally fixed three behavioral defects: keyboard-selected submenu opener responds to hover again; first keyboard selection is assigned before fade (does not overwrite input arriving during fade); outside/focus polling starts as soon as the root HWND is shown, before waiting for entry animation. Existing 200ms submenu grace and native three-level ownership/Z-order retained. Rename overlays a fixed-size editor without resizing or repositioning the menu.
- Build `dotnet build HaloBattery.sln --configuration Release`:0errors/0warnings. Test `dotnet test HaloBattery.sln --no-build --configuration Release`:467passed/0failed/0skipped.20 obsolete tests belonged to the removed CPU/Tk highlight renderer and were retired with that entire component; no live renderer assertions were skipped or weakened. Core csproj AND new project.assets.json have no Microsoft.WindowsAppSDK/UseWinUI. All311protected HICON/SettingsWindow/Iconify files, TrayLifetimeWindow, TrayApplication and TrayClickPolicy SHA-identical to the task baseline. No new dependencies or C: installs.
- Plain `--demo-tray --verbose`, NO verification Window: native ZOrder3Levels PASS; CoordinatesAfterFocus PASS after actual Shell_TrayWnd foreground, native and visible RECTs equal; RenameStable PASS with real editor focus and0px movement; UnifiedGap PASS menu/card15px@125%; UnifiedSurface PASS for actual material/controller/shadow/animation object properties.3card+menu cycles with18theme changes and forced GC passed, one material connection each;250ms open and167ms close batches complete at finalopacity0. No RPC_E_WRONG_THREAD/unhandled error; no matching Application1000/NETRuntime1026/WER1001 crash events.
- Lifecycle resumed from the exact unfinished milestone, rather than rerunning completed checks: immediate click admission about0.735ms CPU dispatch cost/artificial wait0; toggle closes; native double-click callbacks create visible Settings and immediately retire card; Settings closes without terminating tray; card/menu reopen afterward; actual menu keyboard Up->Enter on Exit is the only termination, exitCode0. Hidden1x1 nonTOPMOST keepalive remained present and unchanged. All owned QA processes exited; none left running.
- IMPORTANT LIMIT: raw live3.results.json retains a FAILED synthetic Settings-foreground assertion (OS denied the activation grant because PostMessage is not genuine Explorer input). It was not overwritten as PASS. The separate live3.resume.json proves the remaining lifecycle/visible-Settings/close/reopen/Exit steps. Genuine foreground behavior was previously maintainer-verified on the unchanged Settings/click code; it was NOT newly proven by this synthetic test. Computer Use could not bind the discovered Settings window due a same-owner-id error; no manual clicks requested. The nonce-protected demo-only QA interface creates no auxiliary XAML Window, injects no global keyboard/mouse input, and uses standard activation only for its owned windows; it is not production focus policy. Actual desktop captures were taken separately after theme colors settled (the earlier day-light.png is a transition frame).
- Evidence: `D:/Ai/Codex/2026-12-03/halobattery-unified-shell/`: build.log,tests.log,scope-check.json,core-boundary.json,no-tk.json,zorder3.json,rename.json,coordinates-after-focus.json,day-dark.json,cycles.json,live3.results.json,live3.resume.json,live3.stdout.log,crash-events.json, fine-calibration-scores.json,last-calibration-scores.json,menu-dark.png,day-dark.png,menu-light-settled.png,day-light-settled.png,retired-source/,surface-agent/.
- Remaining: HUMAN CHECKPOINT2.5 visual acceptance of the calibrated common shell; physical mouse/hover/input behavior and all-DPI appearance are not claimed exhaustively automated. No old Tk harness PASS is used for the new menu. No commits/push/Desktop replacement/release/Phase3.

Current launch:
```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
& 'D:\Ai\Codex\2026-12-03\halobattery-unified-shell\build\bin\HaloBattery.Settings\x64\Release\net10.0-windows10.0.19041.0\win-x64\HaloBattery.Settings.exe' --demo-tray --verbose
```

## Historical stop - immediate tray clicks, accepted UI unchanged (2026-12-03)

Latest maintainer explicitly removes the500ms single-click hold from the previous lifecycle build. STRICTFREEZE BatteryDayWindow(all lifecycle/layout/material/animation),TrayLifetimeWindow(hidden1x1),TkMenuHost,HICON,SettingsWindow/Iconify. Phase3 remains gated. Only click admission/cancellation changed.

- Production code edits ONLY src/HaloBattery.Tray/Shell/TrayApplication.cs and ui/HaloBattery.Settings/UnifiedTrayHost.cs. Removed deferred TraySingleClickGate, native SetTimer/WM_TIMER scheduling and associated pending state. Existing classifier still uses GetMessageTime/GetDoubleClickTime to recognize doubles and deduplicate paired NIN_SELECT/trailing UP, but it no longer delays Flyout dispatch. Every classified single calls presentation in the same native callback. Removed obsolete gate source and its14tests because the user explicitly reversed that behavior; retained all classifier/immediate/dedup/gesture tests, no skipped/weakened assertions.
- DBLCLK changes only routing: existing card.DestroyAsync is invoked synchronously on every owned card BEFORE the first await in OpenSettingsFromTray. Existing unchanged API cancels Composition and Hide immediately, then safely releases owned external links through its existing UI-thread retirement path. Never invokes animated card.Close/167ms wait for DBLCLK. A generation check immediately after OpenDay's menu-hide await rejects a canceled first-click continuation BEFORE it can toggle/destroy a newer surface. Existing cleanup/keepalive/Settings internals unchanged.
- Build dotnet build HaloBattery.sln --configuration Release:0warnings/0errors. Tests dotnet test HaloBattery.sln --no-build --configuration Release:487passed/0failed/0skipped. Current output D:/Ai/Codex/2026-12-03/halobattery-immediate-click/build; prior lifecycle/exact-replica outputs preserved.
- Ordinary fresh --demo-tray --verbose PID42888, NO verification/test Window, no report/run-for flags. Native regression posts owned-PID Shell messages/keys/WM_CLOSE and observes real windows. Immediate single admission samples16.1216ms first cold dispatch, then0.5128/0.3899/0.8134/0.5462/0.4322ms (callback log -> host OpenDay request). These are measured CPU/dispatch costs, not claimed zero end-to-end rendering latency. Artificial wait is0ms; there is no scheduling gate. DBL during entry hid old native HWND in22.7604ms from posted callback; callback->Settings opening11.9664ms, no167ms dismiss wait.
- Lifetime regression PASS: immediate card->RMB/menu alive; repeat same-key single toggles closed and late paired SELECT does not reopen; card->Esc alive; double-click->Settings activated, close alive; menu Settings->close alive; card/menu reopen afterward; final actual menu Exit ONLY ends process, LASTEXITCODE0 and message-loop log exitRequested=True/exitCode0. Every alive checkpoint waited2seconds. Normal-process keepalive remained hidden1x1/nonTOPMOST. No matching ApplicationError1000/NETRuntime1026/WER1001 crash events.
- Important test distinction: synthetic PostMessage does NOT carry Explorer's foreground activation grant. Initial synthetic foreground assertion correctly failed against Chrome; it was not treated as a production focus bug and no OS focus bypass was added. Computer-use skill/sky list_apps/list_windows did not expose the existing WinUI window, so the maintainer performed a real tray double-click and confirmed Settings appeared over Chrome. Native logs independently show beforeGranted=True/afterGranted=True with actual HWND==Settings owner on multiple real Shell clicks. Thus lifecycle/timing were automated; foreground behavior was additionally HUMAN-verified via genuine Shell input. Both paths use unchanged SettingsWindow code.
- Earlier test also incorrectly awaited Settings shown when an already-existing Settings window was reactivated (that path logs SettingsWindow activated only). Corrected the test milestone; production code unchanged. Completed prior checkpoints were resumed rather than rerun. Raw failed/interfered test receipts preserved. The final process had additional user clicks/manual foreground verification between automated segments; do not describe the entire combined run as unattended or claim every step was a physical mouse simulation.
- Evidence: D:/Ai/Codex/2026-12-03/halobattery-immediate-click/ build.log,tests.log,plain1.completed.json,plain1.stdout.log,plain1-synthetic-foreground-failure.json,scope-check.json,core-boundary.json,dispatch-check.json,before/,TrayDriver.cs,verify-plain-demo.ps1,resume-plain-demo.ps1,finish-plain-demo.ps1. The original generic test helper still contains the initial strict synthetic foreground assertion; the finish helper records actual Shell foreground proof separately. No evidence silently overwritten as a pass.
- Scope check: all13accepted UI source files byte/SHA-identical, including entire BatteryDayWindow/TkMenuHost and material/animation/placement wrappers. TrayLifetimeWindow SHA identical. All311protected renderer/SettingsWindow/Iconify files identical. Current Core project+transitive assets contain no Microsoft.WindowsAppSDK/UseWinUI. No new dependencies/installation/downloads, no Python edits, no commits/push/Desktop replacement/release/Phase3.
- Exact next step: maintainer may run the NEW D: build for repeat HUMAN CHECKPOINT2.5. Accepted visual/lifecycle code remains frozen; no outstanding code/test operation. Do not replay old500ms delay request or completed builds/tests/captures without new evidence.

Current manual launch:
```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
& 'D:\Ai\Codex\2026-12-03\halobattery-immediate-click\build\bin\HaloBattery.Settings\x64\Release\net10.0-windows10.0.19041.0\win-x64\HaloBattery.Settings.exe' --demo-tray --verbose
```

## Historical stop - ordinary demo lifetime fixed, visuals frozen (2026-12-03)

Latest maintainer has ACCEPTED the current HICON, BatteryDayWindow and TkMenuHost visuals. STRICTLY FREEZE design/layout/materials/fonts/animations/HICON; no more visual retries. The task was ordinary --demo-tray process lifetime and double-click routing only. Phase3 remains gated at repeat HUMAN CHECKPOINT2.5.

- Before fix, both reported sequences reproduced against the unchanged accepted D: build with NO verification window. Three initial RMB menus survived; LMB card -> RMB caused process36036 to exit0 after owned external-link retirement. LMB+DBLCLK caused process35700 to exit0 at Settings splash-start163.9ms. Matching ApplicationError1000/NETRuntime1026/WER1001 events were absent. This is normal WinUI last-XAML-Window message-loop termination, not an observed0xc0000409/native crash. Old live5 was masked by its visible verification Window. Native tray HWND and Tk top-levels do NOT retain WinUI Application lifetime.
- Added TrayLifetimeWindow, held strongly by UnifiedTrayHost before any transient XAML Window exists. No Content/backdrop/Show/Activate; excluded from switchers; TOOLWINDOW,noAPPWINDOW,noTOPMOST; stripped native frame; verified hidden physical1x1. It stays for the entire tray lifetime and closes ONLY after explicit Exit retires other UI. No fullscreen owner or menu involvement. Initial implementation exposed a6x6 minimum frame; removing its own frame fixed that without touching visible surfaces.
- UnifiedTrayHost tracks every created card until actual Closed, including the167ms dismissal interval after its toggle pointer has cleared. Retirement errors are observed; UI-thread external-link cleanup is unchanged. Exit invalidates new admissions and waits pending opens, real Settings Closed (not merely a second async shutdown method returning), then all card retirement BEFORE bridge/runtime/keepalive cleanup. A non-UI reporting/disposal failure cannot strand an already-disposed host behind its keepalive. Settings source files remain untouched.
- Single mouse/select activation is deferred until the original message-time + GetDoubleClickTime deadline on a one-shot native SetTimer at the EXISTING Shell callback HWND. WM_TIMER is lower priority than queued tray messages. DBLCLK/double-release cancels the pending single and opens Settings immediately: no BatteryDayWindow construction/reveal on that gesture. NIN_SELECT pairing remains independent of queued processing delay; NIN_KEYSELECT is immediate; right/context/keyboard cancel pending singles/reset abandoned gesture history. Different-icon singles retain their original key; actual icon/device/anchor is resolved again before dispatch. This changes click admission timing ONLY, never an animation duration/easing. No Task.Delay/periodic timer worker used for click classification.
- Final commands: dotnet build HaloBattery.sln --configuration Release =0errors/0warnings. dotnet test HaloBattery.sln --no-build --configuration Release =501passed/0failed/0skipped (+26 meaningfully exercised click gate/policy cases). Output in D:/Ai/Codex/2026-12-03/halobattery-lifecycle/build. Existing D: SDK/NuGet/hidapi/Tcl roots reused; no prerequisite installs/downloads on C:.
- REQUIRED ordinary-mode live run plain4, fresh PID42128, EXACT arguments --demo-tray --verbose (no --demo-ui-smoke, no --report, no --run-for, no extra test Window). External owned-PID integration driver posts real native Shell callbacks/keys/WM_CLOSE, observes real HWNDs/logs, no mouse or global keyboard injection. Maintainer allowed an uninterrupted test interval. Every checkpoint waited2seconds and asserted HasExited=false; menu-required checkpoints also asserted real visible Tk menu. Keepalive stayed hidden1x1/nonTOPMOST; enumeration rejected any shell verification Window.
- plain4 ALLPASS: card->RMB menu; close menu->card->Esc; doubleLMB->SettingsWindow activated+Settings shown with ZERO new Flyout shows; actual Settings WM_CLOSE->Closed; RMB menu Settings->activated/shown->actualClosed; card/menu reopen after Settings. Final actual menu Exit action was the only process termination: LASTEXITCODE=0, log Exit requested / Exit completed / WinUI Application message loop returned exitRequested=True exitCode=0. No matching1000/1026/1001 crash events; Application log read access independently confirmed. Earlier plain2 reattached and plain3 fresh runs also passed. Failed startup/parser/file-sharing/interfered manual runs are preserved, not counted as passes; failed own startup32632 was stopped after exact path/PID validation. Final owned test copies exited via Exit and none remain running.
- Visual scope proof: all13whole-file SHA hashes of accepted BatteryDayWindow,TkMenuHost,card/material/animation/placement/deactivation/Lucide/menu/highlight/tooltip wrappers unchanged. All311protected renderer/SettingsWindow/Iconify files unchanged. Current Core csproj AND new transitive project.assets.json have no Microsoft.WindowsAppSDK/UseWinUI. No HICON renderer, SettingsWindow, Iconify, Python sources, visual assets or visual values modified.
- Evidence: D:/Ai/Codex/2026-12-03/halobattery-lifecycle/ baseline-menu.receipt.json,baseline-double.receipt.json and stdout/events,build.log,tests.log,plain4.receipt.json,plain4.stdout.log,plain4.stderr.log,scope-check.json,core-boundary.json,TrayDriver.cs,verify-plain-demo.ps1. The native integration test is purposely not a physical mouse simulation and creates no verification window. It does exercise ordinary production presentation/admission/Window-count paths. Verification Window remains available ONLY for the separately opted-in old --demo-ui-smoke harness.
- No commit/push/Desktop replacement/release/Phase3. Exact next unfinished step: maintainer may manually repeat real-click lifecycle/double-click checks on the NEW local D: build; accepted appearance is frozen. Do not replay old visual requests, completed captures/builds/tests or failed launches without concrete new evidence.

Current manual launch:
```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
& 'D:\Ai\Codex\2026-12-03\halobattery-lifecycle\build\bin\HaloBattery.Settings\x64\Release\net10.0-windows10.0.19041.0\win-x64\HaloBattery.Settings.exe' --demo-tray --verbose
```

## Historical stop - literal reference replica (2026-12-03)

Authority: latest maintainer request `c45ba582-2485-4564-afb5-ce1963588f17/Pasted text.txt`. It explicitly rejects the last two visual iterations and supersedes their WinUI MenuFlyout requirement. All older current-stop sections below are historical evidence, NOT the current design. Stop at repeat HUMAN CHECKPOINT 2.5; Phase 3 remains gated.

- Audit completed BEFORE implementation. Exact local uncommitted `review-kofi-546/source` branch `feat/battery-day-flyout` supplied BatteryDayWindow plus helpers/fonts. Actual GitHub main `halo/flyout.py` blob `dab972a626c1366d51403b0e59d71612bb5f767d` matched local/review Python source. Detailed audits and source checksums: `D:/Ai/Codex/2026-12-03/halobattery-exact-replica/flyout-reference.md`, `menu-reference.md`, `remote-main-verification.json`. All 15 reference inputs (including producer) unchanged; packaged Google Sans 400/500 hashes match source/reference.
- Flyout: restored literal single XAML layout, original Google Sans files, original Lucide vector paths (private ReferenceDayLucide, no protected Settings/Lucide edits), width360DIP, margins19,17,19,11, summary0,11,38,11, plot75DIP, radius8, contour#66757575 at1DIP. NO added divider, two-layer material or procedural noise. SystemBackdropElement + DesktopAcrylicController Base: light#FFF3F3F3/tint0/luminosity.9/fallback#FFEEEEEE; dark#FF202020/tint.5/luminosity.96/fallback#FF1C1C1C; input-active policy retained. ThemeShadow elevation32 is inside the same animated compositor subtree.
- Card animation: original whole-surface translation36DIP plus opacity0->1 over250ms cubic(0,0,0,1); close167ms cubic(1,0,1,1) to offset36/opacity0 BEFORE Hide. Original cloak/PrepareShow/Position/Activate/enqueued-reveal order retained. Info hover150ms dwell,250ms in/200ms out cubic(.33,0,.67,1); static chart, no authored chart/scale animation. Public source mechanism restored; no claim to private Shell animation APIs or measured all-DPI first-frame smoothness.
- Menu: removed stock WinUI MenuFlyout and fullscreen owner. C# state machine embeds the same Tcl/Tk8.6 Canvas/Entry renderer in a lazy dedicated STA thread IN the unified application process. No Python or extra process. Same Segoe UI Variable Text13px@96DPI, header bold700/body normal400/detail11, source measured line metrics, per-value ties-to-even DPI rounding. Same Win32 SetWindowCompositionAttribute19/ACCENT_POLICY(4,2,0x99202020dark or0x99F3F3F3light,0), DWM33=2/dark20=1. Same catchers/colourkey/native layered AA hover, true alpha26/255dark or18/255light; Tk overlay fallback recovered on native failure. Native highlight14full-BGRA Python golden hashes pass. Native resource failures retain independent DWM decoration. Inline rename keeps source entry dimensions and exact menu RECT on entry; successful long-name COMMIT can refit just as Python does. Async edit generation/model guards are technical in-process adaptations only.
- Menu timings: original120ms LINEAR entry via Tk after15; immediate close (source has no close fade); native name-hint650ms dwell +120ms smoothstep fade via after15. Submenu grace200ms and outside/focus poll30ms use C# monotonic deadlines on the Tk dispatcher loop rather than Python's Tk timer callbacks; durations/state logic unchanged, scheduler implementation differs. Ordinary hover has no tween. No generic legacy CounterItem/pencil/preferences producers were introduced beyond the existing Phase2.5 TrayMenuEntry model; those Python emergency controls are not claimed as implemented.
- Exact reference gaps are DIFFERENT: Python menu8DIP, actual original card producer12DIP. Latest literal-replica request supersedes earlier same-gap12 claim. At125% native run: menu10px/card15px. The check is now ReferenceGaps, not the old incompatible ConsistentGap assertion. Real Shell_NotifyIconGetRect anchoring, repeat-click toggle/double-click Settings routing retained.
- Technical lifecycle fixes retained: owned external backdrop target closed explicitly on UI thread before Window.Close; safe controller theme mutation retains one link. Native menu failures do not crash shutdown, pending shows are canceled by hide, stale async rename cannot close a new editor. One process owns tray/lazy Settings/card/menu; no new IPC.
- Build/runtime dependency: `ReferenceMenuRuntime.targets` copies an EXISTING Tcl/Tk8.6 runtime when HALOBATTERY_TK_BUILD_ROOT is set; runtime resolves app-local Tk (or explicit HALOBATTERY_TK_ROOT). Verified root `D:/Program Files/HaloBattery/_internal` supplies tcl86t.dll,tk86t.dll,zlib1.dll,_tcl_data,_tk_data,tcl8 and its bundled license. Copied ONLY into new D: build output; no download/install/C: dependency installation. A clean machine/build must supply the licensed runtime explicitly; this step does not configure release CI/distribution.
- Final build: `dotnet build HaloBattery.sln --configuration Release` =0warnings/0errors. Final suite: `dotnet test HaloBattery.sln --no-build --configuration Release` =475passed/0failed/0skipped. Core project AND current transitive package assets contain no Microsoft.WindowsAppSDK/UseWinUI. All311protected renderer/SettingsWindow/Iconify files match their pre-task SHA baseline. No Python source changes.
- Final native live5 run: ALL8PASS, exit0, host shell-checks-pass/Error=null. OwnerInvisible: hidden1x1 Tk interpreter root; no fullscreen owner. ZOrder3Levels nativeindices18->15->12 (child strictly above parent). CoordinatesAfterFocus after actual external Shell_TrayWnd foreground: rect1==rect2==(2114,1084,225,286),0pxdelta. RenameStable same RECT before/after real Tk Entry focus after event dispatch. ReferenceGaps10/15px@125%. ReferenceFlyoutVisuals: no native frame, Acrylic active, original constants/layout/brushes. FlyoutLifecycle3recreations/9themechanges/forcedGC: one material connection each,250ms open batch completed,167ms close batch completed/finalopacity0 beforeHide, no RPC_E_WRONG_THREAD/fail-fast observed. This is bounded lifecycle evidence, not a long-run RAM/FPS benchmark. Integration script replays actual tray dispatch against real icon RECTs and same rename handler; it does not pretend to be a physical mouse double-click. UIA invokes the owned test button without mouse/keyboard input; foreground intentionally changes for focus tests.
- Evidence: `D:/Ai/Codex/2026-12-03/halobattery-exact-replica/` build.log,tests.log,live5.json.shell-checks.json,live5.json.events.log,live5.json.host.json,live5.exitcode,live5.json.flyout.png,live5.json.menu-root.png,live5.json.menu-third.png,live5.json.menu-rename.png,protected-check.json,reference-check.json,font-check.json,core-boundary.json. Earlier failed live1(loader zlib) and live2(immediate focus assertion before Tk mapped Entry), and passing live3/live4 preserved. No claims inferred from WGC about actual desktop Acrylic blending; it does not capture that faithfully.
- Remaining HUMAN review: visually compare original/reference vs this local build at100/125/150/200%DPI and light/dark, first frame/fade/slide/shadow/material, true RMB/doubleclick/keyboard/hover/submenu/cancel/rename, taskbar/volume focus and real toggle/doubleclick Settings. System ThemeResources, DWM shadow/grain/fallback and installed fonts remain Windows-controlled; source/API parity is not a guarantee of screenshot-identical pixels across machines. No HICON renderer/SettingsWindow/Iconify edits, commits/pushes/Desktop replacement/release/Phase3.

Current manual launch (app-local Tk already bundled in this isolated build):
```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
& 'D:\Ai\Codex\2026-12-03\halobattery-exact-replica\build\bin\HaloBattery.Settings\x64\Release\net10.0-windows10.0.19041.0\win-x64\HaloBattery.Settings.exe' --demo-tray --verbose
```

## Historical stop - invisible menu owner and unified card animation (2026-12-03)

This supersedes earlier shell retry/current-stop sections below. The maintainer manually accepted menu coordinate stability, three-level stacking and the 12 DIP gap before this task; those checks remain PASS. Stop again at HUMAN CHECKPOINT 2.5; no provider waves.

- Menu owner: the compositor-transparent full-work-area HWND could still expose an opaque black window backing. It is now WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT with SetLayeredWindowAttributes alpha=0/LWA_ALPHA, established and read back BEFORE first Show and checked before subsequent shows. The working XAML viewport is retained deliberately; tiny-owner clipping is not reintroduced. Only the owner has zero alpha, never the independent native MenuFlyout popup HWNDs. No TOPMOST/Z-order changes.
- Typography: device name inherits the native command font/size and measured name-row height, with SemiBold only; details remain a separate smaller line. Settings is Normal. Native run: Segoe UI Variable,14 DIP,40 DIP row for both name/ordinary command; weights600/400. Rename freezes existing measured name/editor/header/presenter dimensions, verifies real TextBox focus, and preserves the exact visible RECT through supported popup offsets after layout. Before/after=(2118,1025,247,340),0 px delta;15px gap both.
- Card animation: audited the actual uncommitted review-kofi-546/source prototype and pre-rewrite archive. Restored SystemBackdropElement Acrylic plus grain, resource contour, content and one constant low-elevation ThemeShadow under ONE public compositor root. Unified translation20DIP/fade0->1 over180ms cubic(.1,.9,.2,1). Native DWM frame/shadow disabled, so no stationary empty frame precedes the content; no CPU HWND-frame animation. This intentionally supersedes the incompatible stationary-DWM-frame approach. A minimal12DIP transparent owner inset contains the single shadow; real visible panel bounds exclude it and retain the exact taskbar gap.
- Material/layout: same DesktopAcrylic tint/luminosity as accepted previous layers, plus a shared64x64 bounded monochrome tile at opacity0.012. Divider moved above Today; Today/chart/legend use the lower layer. Removed the extra footer padding and redistributed spacing around the split. Divider/contour share the EXACT same brush object and both measure one physical pixel.
- Resource lifecycle: exactly one owned external backdrop link per card. Theme changes mutate the existing controller/configuration, never replace the link. Retire closes the owned SystemBackdropElement target explicitly on the UI thread before Window.Close; borrowed Window target is never manually closed. Live stress: initial card plus3recreations,9theme changes and forced finalizer/GC between cycles; each card kept material ConnectionCount=1, no RPC_E_WRONG_THREAD/fail-fast observed. This is bounded lifecycle evidence, not a long-run RAM benchmark.
- Additional user-reported animated-tray-tooltip defect: image-only native notifications now retain NIF_SHOWTIP with NIF_GUID|NIF_ICON, without NIF_TIP or rewriting tooltip text. New wire-contract regression added; HICON rendering/ownership code remains untouched. Visible hover stability still belongs to manual review.
- Final build: `dotnet build HaloBattery.sln --configuration Release` =0warnings/0errors. Final suite: `dotnet test HaloBattery.sln --no-build --configuration Release` =455passed/0failed/0skipped. Core project/current transitive package assets: no Microsoft.WindowsAppSDK/UseWinUI. All311protected renderer/SettingsWindow/Iconify files remain byte/SHA-identical to the task baseline.
- Live verification `live3.json.shell-checks.json`: all8PASS - OwnerInvisible(nativealpha0in3samples), ZOrder3Levels(31->30->29), CoordinatesAfterFocus(nativeRECTidenticalafteractualShell_TrayWndforeground), MenuTypography, RenameStable, ConsistentGap(menu/card15pxat125%=12DIP), FlyoutSurface(nativeDWMframeenabled0/Acrylicactive/sharedbrush/divider1px), FlyoutLifecycle. Tests use actual icon rectangles/HWNDs/foreground/native Z-walk. Rename test calls the same double-tap presentation handler and verifies real TextBox focus; manual actual double-click dispatch remains human review. GUI access tools did not expose the verification window, so the maintainer pressed Run verification. Fixed test-start pointer-UP interference and spaced independent synthetic click cycles beyond the OS double-click interval; original geometric assertions were not relaxed.
- Evidence root: `D:/Ai/Codex/2026-12-03/halobattery-shell-polish/`: build.log,tests.log,live3.json.shell-checks.json,live3.json.events.log,live3.json.host.json,live3.json.flyout.png,live3.json.menu-rename.png,protected-check.json,core-boundary.json,before-polish.zip. Failed/unfinished earlier runs preserved as diagnostic history. Host report shell-checks-pass/Errors=null; owned test process35056 observed exited, no owned test window left. Exit code was not retained by the detached launcher, so do not invent one. WGC alone cannot prove exact wallpaper/backdrop blend or first-frame visual smoothness.
- Exact next step: manual repeat Checkpoint2.5 using NEW isolated D: build below. Check no black rectangle, actual double-click rename/gap, whole-card entry/frame/noise/shadow and live animated tooltip persistence. No commits/push/Desktop replacement/releases/workflow edits/Phase3.

Current manual launch (new isolated output; previous output was left untouched while another test copy was running):
```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
& 'D:\Ai\Codex\2026-12-03\halobattery-shell-polish\build\bin\HaloBattery.Settings\x64\Release\net10.0-windows10.0.19041.0\win-x64\HaloBattery.Settings.exe' --demo-tray --verbose
```

## Historical stop - clean Windows 11 tray shell (2026-12-03)

This supersedes every earlier popup-owner/positioning retry and current-stop entry in this document. Implementation is ready for repeat HUMAN CHECKPOINT 2.5; the human checkpoint has NOT passed and Phase 3 remains gated.

- Replaced the rejected popup owner/placement layer. Each invocation resolves a real Shell_NotifyIconGetRect anchor and its monitor WorkArea/DPI, synchronously applies owner bounds with HWND_NOTOPMOST and claims foreground before creating a NEW stock WinUI MenuFlyout. Native menu styles, Acrylic, checks/radio items and animations remain; no popup Z-order promotion or timer workaround. Closed posts WM_NULL, hides the owner and completes its lifetime before the next surface.
- Shared TrayShellGeometry/TrayPopupPlacement provides a 12 DIP taskbar gap and screen insets, all-edge placement, negative-coordinate/oversize validation. The native BatteryDayWindow uses DWM rounding/default border/shadow, no transparent shadow margins or WS_EX_LAYERED. DesktopAcrylic backs LayerFillColorDefaultBrush body and transparent legend/footer, separated by a one-physical-pixel CardStrokeColorDefaultBrush divider.
- Entry is a public compositor translation of the single XAML body/footer surface: 20 DIP, 180 ms, cubic (0.1,0.9,0.2,1), no whole-surface opacity fade and no per-frame SetWindowPos. IMPORTANT LIMIT: native window frame, backdrop and DWM shadow remain stationary; this does not claim access to the private whole-window Shell Quick Settings animation.
- Shell duplicate-up/NIN_SELECT handling now consumes the same-release companion once independently of dispatch delay, using queued message timestamps. Single-click toggle and double-click Settings routing are preserved. No HICON renderer, SettingsWindow or Iconify changes were made in this rewrite: all 311 protected source files match the scope baseline by SHA-256.
- Final commands: `dotnet build HaloBattery.sln --configuration Release` = 0 warnings / 0 errors; `dotnet test HaloBattery.sln --no-build --configuration Release` = 454 passed / 0 failed / 0 skipped. Core project and current transitive assets contain no Microsoft.WindowsAppSDK/UseWinUI.
- Actual live demo verification: all three PASS, process PID 38420 exited 0. Native cascade HWNDs root 0x1b71170 (Z index 38), device 0x2b3114 (37), low 0x19d121c (36), so every child is strictly above its parent. Owner WS_EX=0x100 (no TOPMOST); popup WS_EX=0x8200000. Actual foreground transferred to external Shell_TrayWnd 0x6f0da6. Coordinate test rect1=rect2=(2098,1084,293,307), exactly 0 px delta. Menu and day-window visible gaps both 15 physical px at 125% = 12 DIP.
- Tests are independent: UIA submenu expansion changes WinUI's cached input modality. Initial None-input menu used stock 40-DIP rows (331px height), subsequent Keyboard-input menu stock 32-DIP rows (281px height). The prior combined test correctly failed because it compared across that modality change; it is retained as `final-live.json.shell-checks.json`. The focus test now captures a fresh baseline AFTER the cascade test, then transfers focus/reopens without another UIA input action. Its exact-rectangle assertion is unchanged; native sizing was not overridden. See upstream MenuFlyout_Partial.cpp CacheInputDeviceTypeUsedToOpen and MenuFlyoutItemBase_Partial.cpp GetShouldBeNarrow.
- Evidence: `D:/Ai/Codex/2026-12-03/halobattery-clean-shell/verified-build.log`, `verified-tests.log`, `verified-live.json.shell-checks.json`, `verified-live.json.events.log`, `verified-live.exitcode`, `verified-core-boundary.json`, `protected-check.json`. GUI checks used real icon RECTs/native HWNDs, semantic UIA Invoke/Expand, actual focus transfer and native Z walking. No mouse/keyboard input was generated; foreground focus was intentionally changed for the test. WGC captures cannot establish desktop Acrylic blending by themselves.
- Next step is ONLY manual repeat HUMAN CHECKPOINT 2.5: actual RMB/reopen after clicking sound/taskbar, three-level submenu visibility, card first/repeated opening/slide/material/shadow/deactivation, click toggle/double-click Settings, light/dark and 100/125/150/200% DPI. No owned debug host remains running. No commits, pushes, Desktop replacement, release/workflow changes or Phase 3 provider work occurred. Earlier resource measurements are historical; this shell rewrite has no new RAM benchmark claim.

Manual launch from the already-built D: output:
```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
& 'D:\Ai\Codex\2026-12-02\halobattery-phase1\build\bin\HaloBattery.Settings\x64\Release\net10.0-windows10.0.19041.0\win-x64\HaloBattery.Settings.exe' --demo-tray --verbose
```

## 1. Mission & Context
Migrate **HaloBattery** from the Python codebase (`halo/`, `providers/`, `tests/`) to a native **C# (.NET 10)** solution while reusing and integrating the existing WinUI 3 settings UI in `ui/`.

- **Active branch:** `v2-csharp` (never commit breaking changes to `main`).
- **Source of truth after accepted Stage 4.3:** C# implementation, unchanged `tests/golden/`, SHA-pinned `tests/HaloBattery.Tests/Fixtures/` and archived legacy provenance. Python application/source tests were retired under explicit maintainer authorization; use the recorded pre-removal archive or historical Git source for comparisons.
- **Progress tracking:** After every completed task/PR, update `MIGRATION_STATUS.md` with completed items, test counts, and known discrepancies.

---

## 2. Hard Architectural Invariants (DO NOT VIOLATE)

1. **Single WinUI 3 process (approved Phase 2.5):**
   - The existing WinUI project is the unified application entry point for tray, flyout and lazy Settings windows. All visible UI uses WinUI 3.
   - `HaloBattery.Tray` becomes a thin in-process native adapter/runtime library, not a second application. Keep the existing Shell_NotifyIcon adapter; do not add H.NotifyIcon.WinUI.
   - `HaloBattery.Core` remains strictly free of Microsoft.WindowsAppSDK and UseWinUI, including transitive dependencies.
   - One application service owns config/history writes. Settings binds directly to in-process services. No cross-process messaging layer is planned.
   - Settings windows are created lazily, closed fully and dereferenced. Event-triggered trimming is allowed only after 10-15 seconds of UI inactivity, never from a recurring timer.
2. **WinRT OS APIs Without Windows App SDK:**
   - Use TFM `net10.0-windows10.0.19041.0` in all projects (`Core`, native adapter, unified WinUI host, `Tests`) to access native WinRT (`Windows.Devices.Bluetooth`, `Windows.Gaming.Input`) without pulling in Windows App SDK.
3. **HID Transport Parity (`hidapi.dll` First):**
   - Do **NOT** replace `hidapi` with `HidSharp` during the initial migration.
   - Wrap native `hidapi.dll` via `[LibraryImport("hidapi.dll")]` behind an injectable `IHidTransport` interface. This guarantees identical OS-level interface enumeration, report ID `0x00` handling, and `hid_read_timeout` behavior for picky 2.4 GHz dongles.
4. **Backward Compatibility:**
   - Must read and migrate existing user configs (`%APPDATA%\HaloBattery`), portable-mode configs, battery discharge history, and emit the exact section structure expected in `diagnostics.txt`.
5. **Single Rendering Engine:**
   - Icon/ring/SVG rendering (`SkiaSharp` + `Svg.Skia`) lives in `HaloBattery.Core`. The unified WinUI host uses this renderer for both native HICON generation and Settings preview. Match the actual Python geometry/alpha: fixed256px integer ring coverage/BOX at tray sizes, reviewed physical glyph masks, and4x Skia supersampling for vector controls/custom SVG. Do not reintroduce the superseded float-stroke ring approximation.
6. **Byte-Exact Provider Verification:**
   - Never guess HID report formats, magic bytes, bitmasks, or report IDs. Every ported provider must pass golden test vectors extracted from Python `tests/`.


7. **Approved Phase 0 decisions (2026-12-02):**
   - All projects target `net10.0-windows10.0.19041.0`. The Phase 2.5 decision supersedes process separation: the WinUI host owns all UI and the tray adapter in one process. Core and Tray have the strict no-WindowsAppSDK/UseWinUI boundary, including transitive dependencies.
   - Config/history reads use `AllowTrailingCommas = true`, `ReadCommentHandling = JsonCommentHandling.Skip`, and `NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals`. Legacy bare Python NaN/Infinity/-Infinity also require tolerant ingestion. Sanitize all nonfinite numbers to null or safe defaults. Writes must always be strict RFC 8259 JSON.
   - Core owns ProfileResolver/AppPaths and preserves portable rules in docs/migration/contracts.md. The unified host resolves --profile-dir once and supplies the same profile to all in-process services. Exactly one config/history owner exists.
   - Preserve diagnostics section order/keys and identify v2 with `Runtime: .NET 10 (C#)`, actual .NET version and `Single WinUI 3 process` architecture.
8. **Frozen provider inventory:** 98 concrete provider classes across 115 Python modules (97 factory entries plus separately instantiated Bluetooth). Shared/helper modules are included in the matrix. Provider implementation remains deferred to its designated wave.

---

## 3. Target Solution Layout

```text
HaloBattery.sln
РІвЂќСљРІвЂќР‚РІвЂќР‚ src/
РІвЂќвЂљ   РІвЂќСљРІвЂќР‚РІвЂќР‚ HaloBattery.Core/              # net10.0-windows10.0.19041.0 (NO WinUI)
РІвЂќвЂљ   РІвЂќвЂљ   РІвЂќСљРІвЂќР‚РІвЂќР‚ Abstractions/              # IDeviceProvider, IHidTransport, IClock, ISystemEvents
РІвЂќвЂљ   РІвЂќвЂљ   РІвЂќСљРІвЂќР‚РІвЂќР‚ Transport/                 # HidApiNative (LibraryImport), WinUsb, Serial, BluetoothWinRt, PnpCfgMgr32, XInput
РІвЂќвЂљ   РІвЂќвЂљ   РІвЂќСљРІвЂќР‚РІвЂќР‚ Providers/
РІвЂќвЂљ   РІвЂќвЂљ   РІвЂќвЂљ   РІвЂќСљРІвЂќР‚РІвЂќР‚ Generic/               # GenericHidProtocolProvider + schema loader
РІвЂќвЂљ   РІвЂќвЂљ   РІвЂќвЂљ   РІвЂќСљРІвЂќР‚РІвЂќР‚ Definitions/           # Declarative JSON device specs (2.4 GHz mice/keyboards)
РІвЂќвЂљ   РІвЂќвЂљ   РІвЂќвЂљ   РІвЂќвЂќРІвЂќР‚РІвЂќР‚ Vendors/               # Stateful hotspots: Razer, Corsair, Logitech, Mchose, Asus, etc.
РІвЂќвЂљ   РІвЂќвЂљ   РІвЂќСљРІвЂќР‚РІвЂќР‚ Scheduling/                # Isolated per-device polling, rate-limiting, cable+dongle dedup
РІвЂќвЂљ   РІвЂќвЂљ   РІвЂќСљРІвЂќР‚РІвЂќР‚ Rendering/                 # SkiaSharp ring/glyph/text renderer + DPI pixel snapping
РІвЂќвЂљ   РІвЂќвЂљ   РІвЂќСљРІвЂќР‚РІвЂќР‚ Config/                    # Settings schema, portable mode detection, history store, i18n (11 langs)
РІвЂќвЂљ   РІвЂќвЂљ   РІвЂќСљРІвЂќР‚РІвЂќР‚ Diagnostics/               # diagnostics.txt generator
РІвЂќвЂљ   РІвЂќСљРІвЂќР‚РІвЂќР‚ HaloBattery.Tray/              # In-process native adapter/runtime library
РІвЂќвЂљ   РІвЂќвЂљ   РІвЂќСљРІвЂќР‚РІвЂќР‚ Shell/                     # Shell_NotifyIconW (multi-icon), custom menu/flyout, DPI/theme/power/USB hooks
РІвЂќвЂљ   РІвЂќвЂљ   РІвЂќСљРІвЂќР‚РІвЂќР‚ Notifications/             # Toast/balloon + SHQueryUserNotificationState game-mode pause
РІвЂќвЂљ   РІвЂќвЂќРІвЂќР‚РІвЂќР‚ HaloBattery.Settings/          # Unified WinUI 3 application host (existing ui/)
РІвЂќСљРІвЂќР‚РІвЂќР‚ tests/
РІвЂќвЂљ   РІвЂќСљРІвЂќР‚РІвЂќР‚ HaloBattery.Tests/             # xUnit + NSubstitute
РІвЂќвЂљ   РІвЂќвЂќРІвЂќР‚РІвЂќР‚ golden/                        # Exported JSON byte-level test vectors from Python unittest suite
РІвЂќвЂќРІвЂќР‚РІвЂќР‚ tools/
    РІвЂќвЂќРІвЂќР‚РІвЂќР‚ build_settings.ps1              # Unified NativeAOT publisher (PowerShell 7.2+)
```

### Approved Dependencies
- **Win32 P/Invoke:** `Microsoft.Windows.CsWin32` (configured via `NativeMethods.txt`)
- **HID:** Native `hidapi.dll` via `[LibraryImport]`
- **USB / Serial:** `LibUsbDotNet` (or WinUSB P/Invoke), `System.IO.Ports`
- **Graphics:** `SkiaSharp`, `Svg.Skia`
- **Serialization:** `System.Text.Json` with `[JsonSerializable]` source generators
- **Testing:** `xUnit`, `NSubstitute`

---

## 4. Phased Execution Plan

Execute strictly in phase order. Do not start the next phase until the current phase's **Definition of Done (DoD)** passes.

### Phase 0: Contract Freeze & Golden Test Vectors
**Goal:** Create an automated oracle from the existing Python test suite before writing C# logic.

- **Tasks:**
  1. Audit `halo/` config loading, portable-mode detection, history file format, and `diagnostics.txt` output. Document exact JSON schemas in `docs/migration/contracts.md`.
  2. Build `tools/export_golden_vectors.py` to inspect/run Python `tests/` and export deterministic fixtures into `tests/golden/<provider>.json`:
     - Input: VID, PID, UsagePage, Usage, interface number, sequence of mocked HID read/write/feature-report byte arrays (hex strings).
     - Expected output: battery percentage, charging state, online/offline status, device model name, rate-limit / dedup flags.
  3. Classify all files in `providers/` into 3 buckets inside `MIGRATION_STATUS.md`:
     - **Wave 1 (OS Native):** Bluetooth/PnP, XInput/Gaming.Input, basic HID++.
     - **Wave 2 (Declarative JSON candidates):** stateless or simple request/response 2.4 GHz HID devices.
     - **Wave 3 (Complex Stateful Hotspots):** `razer`, `corsair`, `logitech` (advanced), `mchose`, `asus`, and any multi-packet / checksum / stateful protocols.
- **DoD:** `docs/migration/contracts.md` committed; `tests/golden/` covers core protocol responses; `MIGRATION_STATUS.md` populated with all providers categorized.

### Phase 1: Solution Scaffold & Transport Layer
**Goal:** Compilable `.sln` with working hardware transports and unit-tested core abstractions.

- **Tasks:**
  1. Create `HaloBattery.sln`, `HaloBattery.Core`, `HaloBattery.Tray`, `HaloBattery.Tests`, and wire existing `ui/` as `HaloBattery.Settings` (keep `ui/` compiling).
  2. Implement `IHidTransport` and `HidApiNative` (`[LibraryImport("hidapi.dll")]`) supporting `hid_enumerate`, `hid_open_path`, `hid_write`, `hid_read_timeout`, `hid_send_feature_report`, `hid_get_feature_report`, `hid_close`.
  3. Implement `BluetoothPnpProvider` (`Windows.Devices.Bluetooth` + `CsWin32` `CfgMgr32`), `ControllerProvider` (XInput + `Windows.Gaming.Input`), and `SerialTransport`.
  4. Port Config loader/saver (preserving `%APPDATA%\HaloBattery` & portable mode), 11-language localization loader, battery history/ETA calculator, and `diagnostics.txt` generator.
  5. Implement `MockHidTransport` + golden vector runner in `HaloBattery.Tests`.
- **Verification:** `dotnet build HaloBattery.sln && dotnet test`
- **HUMAN CHECKPOINT 1:** Maintainer runs a quick CLI probe on Windows to confirm `hidapi.dll` enumerates and reads at least 1 real 2.4 GHz dongle and 1 Bluetooth device.

### Phase 2: Win32 Tray Host, Polling Engine & SkiaSharp Renderer
**Goal:** Headless-to-tray background app running at < 25 MB idle RAM with crisp DPI-aware icons.

- **Tasks:**
  1. Port polling coordinator from `halo/`: isolated per-device tasks with `CancellationToken` and per-dongle timeouts so one stalled receiver never blocks others; preserve rate-limiting and wired+dongle deduplication.
  2. Port `halo/icons.py` to `SkiaSharp` + `Svg.Skia`: rings, filled icons, percentage text, charging animation, Lucide/Iconify glyphs, `HICON` conversion with pixel-snapping for 16Р“вЂ”16, 20Р“вЂ”20, 24Р“вЂ”24, 32Р“вЂ”32 px.
  3. Implement Win32 message-only window + `Shell_NotifyIconW` manager (multiple tray icons, tooltips, context menu / flyout trigger).
  4. Handle OS lifecycle events cleanly: `WM_DPICHANGED`, `WM_SETTINGCHANGE` (Light/Dark theme), `WM_POWERBROADCAST` (sleep/wake recovery), `WM_DEVICECHANGE` (instant USB attach/detach instead of aggressive polling).
  5. Port notification manager with `SHQueryUserNotificationState` fullscreen-game suppression and Windows autostart toggle.
- **Verification:** `dotnet test` + verify Core excludes Windows App SDK (Phase 2.5 boundary).
- **HUMAN CHECKPOINT 2:** Maintainer visually verifies `HICON` sharpness at 100% / 125% / 150% DPI, sleep/wake recovery, and fullscreen game notification pause on Windows 11.

### Phase 3: Porting Providers (In Waves)
**Goal:** Reach full hardware parity with Python v1.x without copy-paste bloat.

- **Wave 1 (OS Native & Baseline):**
  - Complete Bluetooth/PnP, Xbox/PlayStation/Switch controllers, and baseline Logitech HID++.
- **Wave 2 (Declarative JSON Consolidation РІР‚вЂќ Batchable):**
  - Implement `GenericHidProtocolProvider` driven by `Providers/Definitions/*.json`.
  - Schema must support: VID/PID list, UsagePage/Usage filter, interface match, report type (`output` vs `feature`), request payload hex, response offset/mask/formula for battery & charging flags, optional min/max voltage curve, and rate-limit interval.
  - Convert simple 2.4 GHz providers in batches of **5РІР‚вЂњ10 providers per task/PR**, validating every device against `tests/golden/`.
- **Wave 3 (Stateful Hotspots РІР‚вЂќ STRICTLY 1 VENDOR PER TASK/PR):**
  - Port individually with dedicated unit test suites mirroring Python edge cases:
    1. `razer`
    2. `corsair`
    3. `logitech` (advanced multi-device / bolt / unifying / wired+wireless dedup)
    4. `mchose`
    5. `asus`
    6. Remaining custom protocols from `MIGRATION_STATUS.md`
  - Refactor monolithic `poll()` methods into clean state/protocol classes while keeping byte behavior identical.
- **Verification (per PR):** `dotnet test --filter "FullyQualifiedName~<Vendor>"` + full `dotnet test`.

### Phase 4: Complete In-Process Settings Integration
**Goal:** Finish all Settings/catalog/update features using direct application services.
- Complete in-process snapshot/config/events/diagnostics/refresh APIs.
- Share Core rendering in Settings previews; preserve Iconify assets/attribution.
- Verify lazy Settings creation, full close/release and hot config updates.
- No separate Settings process or transport layer.
- **HUMAN CHECKPOINT 3:** verify feature parity and resources in the unified process.

### Phase 5: Packaging, Benchmarks & Beta Release
**Goal:** Ship `v2.0.0-beta.1` alongside stable Python v1.x.

- **Tasks:**
  1. Configure `dotnet publish` profiles:
     - Installer build (`Inno Setup`): unified WinUI host + adapter/Core + native `hidapi.dll` + Windows App Runtime bootstrapper check.
     - Portable ZIP build: self-contained / portable flag check without writing to `%APPDATA%`.
  2. Update GitHub Actions workflows for automated build, `dotnet test`, and artifact publishing on `v2-csharp` tags.
  3. Add benchmark script comparing Python v1.18.0 vs C# v2.0 (cold start, idle RAM, Settings RAM, CPU during charging animation, artifact sizes).
- **DoD:** Green CI build, Installer + Portable ZIP artifacts tested on clean Windows VM/machine, ready for `v2.0.0-beta.1` Pre-release.

---

## 5. Mandatory Codex Execution Rules (Every Task)

1. **Read First:** Before porting any file, read both the Python source (`providers/<x>.py` or `halo/<x>.py`) AND its corresponding Python tests (`tests/test_<x>.py`).
2. **Scope Control:** Keep each PR/commit scoped to a single sub-task, a single Wave 2 batch (5РІР‚вЂњ10 simple devices), or **one** Wave 3 vendor hotspot.
3. **Never Cheat Tests:** Do not relax assertions, skip failing golden vectors, or swallow exceptions silently to make `dotnet test` green. If Python behavior looks buggy, preserve parity first and log a `// TODO(v2-behavior):` note in `MIGRATION_STATUS.md` for maintainer review.
4. **Verify Before Reporting:** Always run:
   ```powershell
   dotnet build HaloBattery.sln --configuration Release
   dotnet test HaloBattery.sln --no-build --configuration Release
   ```
   Include exact command output summary (passed/failed/skipped counts) in the final task report.
5. **Explicit Guardrails:**
   - NEVER add `Microsoft.WindowsAppSDK` or UseWinUI to `HaloBattery.Core`, even transitively. Visible UI belongs only to the unified WinUI host.
   - NEVER delete Python source files before Phase 5 sign-off.
   - NEVER fabricate HID VID/PID pairs, Usage Pages, or packet bytes not present in the existing Python repo or tests.


## Phase 2.5 - approved corrective work and current stop

Checkpoint 2 was inspected on Windows 11; the maintainer found thin/dim rings and undersized glyphs. It is not a visual-parity sign-off. The approved single-process decision supersedes all earlier process-separation requirements.

1. Match halo/icons.py geometry, track opacity, glyph scale/stroke, colors and HICON alpha at 16/20/24/32 px using 4x supersampling and cubic downsampling. Add Python-reference image metrics tests.
2. Use the existing WinUI project as the unified entry point. --probe --json must execute before constructing Application/XAML. --demo-tray remains hardware-free.
3. Keep only the thin hidden Shell adapter callbacks, TaskbarCreated and DPI handling. Replace visible native menus with WinUI Flyout/MenuFlyout, balloons with AppNotificationManager toasts, USB notifications with DeviceWatcher, theme with UISettings and sleep/resume with SystemEvents.
4. Add a cancellation/debounce-tested event-driven MemoryTrimmer: cold start and Settings/flyout close arm one 10-15 second delay; reopening cancels. Full aggressive compacting GC, pending finalizers, then K32EmptyWorkingSet through CsWin32. No periodic trimming.
5. Reuse render surfaces/buffers and bound the active animation frame cache to avoid tick allocations and working-set growth.
6. Build/test Release with 0 warnings/errors, verify the Core dependency boundary, compare reference metrics and record working set before/15 seconds after trimming with animation on/off. Stop at HUMAN CHECKPOINT 2.5; no Phase 3 work.

Phase 2 baseline: 344 tests passed, 0 failed/skipped; build 0 warnings/errors. Previous short JIT smoke working sets were 45.40 MiB static and 56.08 MiB animated. Keep these historical numbers separate from new post-trim resident-memory measurements; trim does not prove a reduction in private allocation. Existing Python/deployed application and release workflows stay unchanged.


## Current durable stop - HUMAN CHECKPOINT 2.5

Implementation is verified: Release build 0 warnings/errors, 357 tests passed with
0 failures/skips. Core remains WinUI-free; the existing ui project is the single
application host and Tray is a library. Python-reference metrics, alpha correction,
Toast resource fix, memory measurements and exact commands are recorded in
MIGRATION_STATUS.md and docs/migration/phase25.md. Current stop is the maintainer's
visual/UI/resource check. Do not start Phase 3. No test host should remain running.
Working-set trimming is explicitly approved here, but does not reduce private
allocation; report both measures and the subsequent page repopulation honestly.


## Repeat HUMAN CHECKPOINT 2.5 after failed live review

The four live failures supersede the earlier implementation-only sign-off. Phase 3 remains gated.
- Final HICON is inspected with GetIconInfo/GetDIBits at 16/20/24/32: every alpha byte matches its Skia input; AND mask is explicitly zero. PNG and DIB loaders were compared; current DIB path chosen for zero mask. Previously CreateBitmap with NULL bits did not initialize the mask. This is a confirmed defect, not proof it caused every visible jagged edge.
- Taskbar-monitor DPI comes from Shell_TrayWnd/MonitorFromWindow/GetDpiForMonitor and GetSystemMetricsForDpi. Live120DPI reported20px HICON,263 semitransparent pixels, zero mask true. Other scales are covered by final-handle tests; real visual comparison remains human work.
- Replaced the unactivated 1px XamlRoot/Flyout setup with an actual foreground-activated borderless WinUI popup and functional window-menu. All-device icon/name/percent/state/ETA/warning rows and refresh/settings actions are present. Work-area/DPI clamping,8-DIP gap, Esc/deactivation dismissal are implemented. The Python halo/flyout.py module itself is the context-menu implementation; do not claim a battery history chart or rename/counter submenus were ported by this fix.
- Actual QA caught KeyNotFoundException(name) while Settings state attempted to format all locale templates without arguments. LabelTemplates now returns unformatted template strings; regression covers all11languages. Lazy Settings open/close/reopen passed in live app QA. Unsupported bridge operations log/present safe errors.
- Demo --verbose emits startup DPI/actual HICON method/size/partial-alpha counts and click/window/command exceptions. Optional --report adds persisted event logs. No mouse input is generated by the internal QA; activated test windows do change foreground focus.
- Release build0warnings/0errors; complete .NET suite368passed/0failed/0skipped. Live UI smoke reported ui-smoke-pass and exit0. Evidence D:/Ai/Codex/2026-12-02/halobattery-phase25-retry/ui-fixed.json.events.log. Native Shell click callbacks were also observed in that run.
- Stop at repeated HUMAN CHECKPOINT2.5. Run the existing unified HaloBattery.Settings.exe with --demo-tray --verbose. Visually compare100/125/150/200%DPI and test real menu actions; do not claim raster metrics alone establish live visual acceptance.


## Current stop: original local day card and stable menu restored (2026-12-02)

This section supersedes the earlier all-device-list popup/menu-window retry. Phase 3 remains gated.

- Found the actual local prototype in `C:/Users/ameyn/.codex/worktrees/review-kofi-546/source`, branch `feat/battery-day-flyout`, HEAD `9b137f1911c45e9704d085e0d31604d66c8c0fd4`. Its uncommitted `BatteryDayWindow.cs`, original Google Sans fonts and untracked shell material/animation helpers are the source of truth. Audit, original diff and SHA evidence: `D:/Ai/Codex/2026-12-02/halobattery-phase25-day-port/`.
- Ported that actual WinUI day card, not a replacement design: one percentage, 48-bin daily chart, continuous-use forecast, compact localized ETA, original material/outline/corners, hover-only contained info with fade, no content ScrollViewer. Core DayHistory keeps bounded wall-clock coverage separately from active-use BatteryHistory/ETA. Compatible `day-history.json`, strict atomic writes, no continuity across restart or long gaps, no forecast for stale/unknown/coarse input or DST-short/long days.
- Device pictograms are rendered from repository SVG geometry through Core Skia at `ceil(18 DIP * XamlRoot.RasterizationScale)`, not enlarged tray bitmaps. Native 125% run confirmed 23px.
- Removed the custom pill-button menu window. Standard `MenuFlyout` uses an activated owner and ready XamlRoot, proper native checks/radio submenus, inline header rename and main's normal menu order. Stable `main` `halo_battery.pyw` content was checked through GitHub (blob `4509d8f354095f2d1a0c6b7a8ac4d049aa5f096d`): Header; This device -> Hide / Low alert -> Default + Off,5,10,15,20,25,30 / Device settings; Settings (General); Refresh; conditional actual update/fallback; Diagnostics; Exit. No invented root Autostart. A nonexistent update/backend is not exposed as a fake command; full update/catalog/fallback integration remains Phase 4.
- Device callbacks resolve current identity; invalid saved thresholds follow the global default; Hide takes priority over Keep disconnected. Settings supports General vs Devices routing. Old asynchronous menu attempts cannot hide a newer menu.
- Confirmed and fixed a native lifecycle crash: official matching Input PDB plus CLR stack showed `ContentExternalBackdropLink::~ContentExternalBackdropLink -> CloseHelper<IContentSite>` on the CLR finalizer, `RPC_E_WRONG_THREAD`, fail-fast `0xc0000409`. Full retirement now explicitly closes the owned external backdrop link on the UI dispatcher, releases the visual tree before native Window.Close, and awaits retirement. It does not keep a permanent hidden full-card cache. Normal theme replacement does not close an active reusable target.
- Taskbar geometry is passed for the correct monitor (Shell_TrayWnd / Shell_SecondaryTrayWnd), preserved on model refresh, and transparent shadow padding is excluded from visible panel placement. Native measured card AND MenuFlyout gap: 10 physical pixels at 120 DPI = 8 DIP. Pure placement cases cover 100/125/150/200%, all four edges, negative coordinates and oversize clamps.
- Final commands: `dotnet build HaloBattery.sln --configuration Release`: 0 warnings / 0 errors. `dotnet test HaloBattery.sln --no-build --configuration Release`: 414 passed / 0 failed / 0 skipped. Core assets/transitive package audit: no WindowsAppSDK and no UseWinUI.
- Live evidence `ui-final-gap.json.events.log` / `.host.json` / native `.day.png` and `.menu.png`: actual MenuFlyout presenter, Settings invoked through its automation Invoke pattern opens General, Settings close/reopen, eight consecutive day-card recreations, idle trim then day-card reopen, process exit 0. First card plus eight iterations plus post-idle card = 10 complete day windows. No hardware/network used by unit tests. GUI QA changes focus but sends no mouse/keyboard input. All owned synthetic hosts exited.
- Earlier successful-looking short smoke results were insufficient: later native finalization crashed. Preserve those failed traces as diagnostic history; only the final clean-exit pass establishes this retry's lifecycle evidence. Resident/private memory numbers from older Phase 2.5 remain historical, not a new low-RAM claim.
- Current exact next step: maintainer repeats HUMAN CHECKPOINT 2.5 on this build. Visually inspect native AA/material/shadow/hover/rename/submenus, 100/125/150/200% DPI and actual taskbar placement, light/dark theme, Escape/deactivation/repeated clicks, sleep/Explorer/notification policy. Do not start provider waves. No commits, pushes, Desktop build replacements or release/workflow changes were made.

Manual run (existing D: output):
```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
& 'D:\Ai\Codex\2026-12-02\halobattery-phase1\build\bin\HaloBattery.Settings\x64\Release\net10.0-windows10.0.19041.0\win-x64\HaloBattery.Settings.exe' --demo-tray --verbose
```


## Active corrective retry - manual review still failed (2026-12-02)

This supersedes prior implementation-only stop reports. HUMAN CHECKPOINT 2.5 has NOT passed; do not start Phase 3.
- Actual manual native callbacks established WM_LBUTTONDBLCLK -> Settings, foreground granted, final UP/NIN_SELECT suppressed. User confirmed Settings opens, but complained of slow opening.
- Settings now selects the requested initial page BEFORE CompleteStartupAsync, avoiding saved-page initialization followed by a second navigation. New phase timings distinguish constructor/startup/reveal.
- Actual manual RMB still produced an invisible menu despite MenuFlyout.Opened, foreground granted and native popup visible/not cloaked. Alpha1 ->255 and popup topmost A/B did NOT fix it. Do not claim menu visibility verified. Current next A/B uses a click-through, nearly transparent work-area owner rather than 32px XamlRoot and correct owner-relative real-anchor DIP coordinates.
- Native GUID registration flag corrected (NIF_GUID=0x20, not NIF_SHOWTIP=0x80); actual anchors resolve by Shell_NotifyIconGetRect HWND/uID then registered GUID, cursor fallback only inside visible overflow. Shared popup gap/insets now12DIP (15px measured at120DPI); prior local8DIP is historical.
- Source-frozen native card correction now moves the entire HWND (finite cancellable motion), reveals after bounded backdrop readiness/compositor pass, restacks below actual taskbar and hides immediately on activation loss. User-reported duplicate shadow/dark flash/lost slide require a new live check. No ThemeShadow/padded shadow root remains.
- Final-HICON source comparison already complete: physical20x20 at125%, Python single-size ICO ->LoadImageW flag0x10. Actual-HICON160-case worst MAE11.578125 ->0.140625/255; mean2.857601 ->0.035723, source-ink worst33.8125 ->0.265625. Geometry uses source-derived fixed256px/Pillow BOX coverage, not former Skia float-strokes/Mitchell rings; control/custom SVG remains4xSkia.
- Latest completed pre-correction full build0warnings/0errors;420tests passed0failed0skipped. A new full build/test and UI check are required after the current menu/native-card edits. Core package audit excludes Microsoft.WindowsAppSDK/UseWinUI transitively. No commits/push/Desktop replacement/Phase3.
- Artifacts: D:/Ai/Codex/2026-12-02/halobattery-phase25-final-retry. Before/after HICON metrics + PNGs, failed UI smoke logs, manual-native.json.events.log, manual-menu-b.json.events.log are preserved. Synthetic posted callbacks do NOT transfer foreground permission; distinguish them from actual user clicks. Unsupported DwmGet34 must not be used to validate border color; validate Set HRESULT and supported Get1/Get37/native frame instead.
- Exact next step: build current sources, run native-card/menu A/B, verify actual visible RMB with user (not only WGC/Opened), read Settings phase timings; then final Release tests/docs and stop repeat Checkpoint2.5. All prior owned manual hosts have time-limited runs; never kill an unknown process.


### Follow-up after manual C (same Phase 2.5 task)

Manual C reported severe flyout lag after HWND-frame movement. That approach is rejected and must not be reported as a successful fix. Current corrective implementation is moving the EXISTING approved card content into a standard WinUI Flyout using its supported SystemBackdrop/compositor animations. No per-frame SetWindowPos remains in the intended solution. An actual transparent compositor backdrop replaces layered alpha1 on popup owners; tiny-owner and alpha-only menu A/Bs were insufficient. The menu visibility issue is still unverified until the next real click.

Last combined BEFORE this new correction: 0 warnings/errors;420/0/0 tests; ui-combined55second run exit0,3icons,Errors[]; UI lifecycle retirement+idle-reopen passed. Synthetic foreground explicitly unverified (posted callbacks lack input rights). Settings phase measurements0.525-0.646seconds, avoiding the initial saved-page detour. Core dependency boundary passed. Raw motion observation exists but its Python coordinates were DPI-unaware/virtualized, so do not equate them with physical positioning metrics.

Native card/current popup work owner: existing retry_popup subagent. Root owns TrayContextMenu, shared TransparentPopupOwnerBackdrop and QA. No build is running; last manual C host PID25032 had --run-for600 and should expire naturally. Check source freeze before next build, then actual user clicks; preserve previous failed logs. Still no Phase3 or pushes.
