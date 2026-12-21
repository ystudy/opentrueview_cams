using System.Security.Cryptography.X509Certificates;
using System.Text;
namespace OpenTrueView.Probe;

/// <summary>
/// Exercises the pre-roll buffer against a simulated camera, so the keyframe-alignment
/// behaviour can be verified before any real hardware is reachable. These should become
/// proper tests once there is a test project.
/// </summary>
public static class SelfTest
{
    private static int _failures;

    public static int Run()
    {
        _failures = 0;

        Console.WriteLine("== Bitstream ==\n");

        EmulationPreventionIsUndoneBeforeFieldsAreRead();
        AVaryingParameterSetDoesNotAccumulate();
        TheStartCodeRewriteWritesTheSameBytesAsTheScan();

        Console.WriteLine("\n== Reading a picture ==\n");

        AJpegStatesItsOwnDimensions();
        WhatIsNotAJpegHasNoDimensions();
        ASnapshotFarUnderTheRecordedWidthUndersells();

        Console.WriteLine("\n== The RTP clock ==\n");

        AWorkingRtpClockIsNeverTouched();
        AStoppedRtpClockIsCaughtAndReplaced();
        ASubstitutedClockContinuesFromWhereTheCameraLeftOff();
        TheThirteenHourTimestampWrapIsNotAStoppedClock();
        ABriefStutterIsNotAStoppedClock();

        Console.WriteLine("\n== PreRollBuffer ==\n");

        RetainsRoughlyTheWindow();
        AlwaysStartsOnAKeyframe();
        SurvivesRequestsOlderThanTheBuffer();
        RespectsTheMemoryCeiling();
        LeadInDeltasBeforeTheFirstKeyframeAreStillEvicted();

        Console.WriteLine("\n== Event classification ==\n");

        StatusTopicsNeverTrigger();
        DetectorTopicsDoTrigger();
        InitialStateIsNotAnEvent();
        ConfiguredTopicsOverrideTheDefault();

        Console.WriteLine("\n== Pixel motion detection ==\n");

        IdenticalFramesAreNotMotion();
        WarmupFramesNeverTrigger();
        APersonSizedObjectTriggers();
        ADistantObjectTriggersAtTheDefault();
        SensorNoiseDoesNot();
        ALightingChangeIsSuppressed();
        APartialLightingChangeIsSuppressed();
        APaleObjectThatKeepsMovingStillTriggers();
        ASubjectSizedChangeIsNeverHeld();
        LightingInAnAlreadyMovingSceneIsNotSuppressed();
        AStalledDetectorCountsItsDrops();

        Console.WriteLine("\n== Detection zones ==\n");

        ARegionRoundTripsThroughText();
        AMalformedRegionIsRefusedRatherThanGuessed();
        ARegionOffTheEdgeIsClampedNotRefused();
        AZoneIgnoresWhatIsInsideIt();
        AZoneChangesNothingOutsideIt();
        TheThresholdKeepsItsMeaningWhenAZoneIsAdded();
        DuskIsStillSuppressedUnderAZone();
        AZoneCoveringEverythingIsRefused();
        AnEmptyZoneWatchesEverything();
        TheMapFindsWhereTheChangeIs();
        TheMapKeepsDiffingFrameToFrameAfterItsBufferFills();

        Console.WriteLine("\n== Trigger audit ==\n");

        AWorkingDetectorEndsObservation();
        ASilentDetectorIsCaughtAndTheObserverPromoted();
        ACameraThatNeverAnsweredIsNotAccusedOfLying();
        AVerdictIsWithdrawnWhenTheDetectorFiresLate();
        OneBurstIsNotEnoughToCondemnACamera();
        AVerdictIsStatedOnce();
        AQuietSceneIsNotAFault();

        Console.WriteLine("\n== Config and credentials ==\n");

        ConfigSurvivesARoundTrip();
        OverridesBeatDefaultsAndDefaultsBeatNothing();
        SecretsRoundTrip();
        OneListIsTheOrderEverySurfaceShows();
        EverySettingSaysWhatItDoesToARunningRecorder();

        Console.WriteLine("\n== Two writers at once ==\n");

        AnInterleavedSaveIsRefusedRatherThanLosingTheOtherChange();
        AConfigThatWasNeverLoadedIsWrittenUnconditionally();
        AStampSaysNothingAboutADifferentFile();
        SavingTheSameConfigTwiceIsNotAConflictWithItself();
        EveryConcurrentUpdateLands();
        NothingIsWrittenWhenTheChangeRefuses();
        AnAuditEntryCannotBeWrittenForASaveThatDidNotHappen();
        TheLockIsBesideTheConfigAndNeverBlocksAReader();

        Console.WriteLine("\n== Camera clocks ==\n");

        TheTimeZoneStringIsWestPositive();
        ZonesAreComparedByMeaningNotBySpelling();
        DriftIsJudgedAgainstWhatReviewNeeds();
        AClockIsPlacedAgainstTheReadingsAroundIt();
        AnUnchangedClockIsNotWrittenDownTwice();

        Console.WriteLine("\n== Decoding for review ==\n");

        AFastAnswerThatIsNotAPictureIsNotAnAnswer();

        Console.WriteLine("\n== What cut the clips ==\n");

        WhatCutTheClipsIsNotWhatTriggeredThem();
        TheSdpCarriesMoreThanTheVideoTrack();

        Console.WriteLine("\n== Retention ==\n");

        RetentionOnlyTouchesDatedCameraFolders();
        ContinuousExpiresBeforeClips();
        TheSpacePassShedsTheSubstreamTierFirst();
        AFortnightOfOperationSettlesAtTheWrittenPolicy();
        AMotionFirstFleetHasNoExpendableTierToShed();
        ALegalHoldOutlivesTheRetentionPolicy();
        ALegalHoldAlsoBeatsTheSpacePass();
        AHoldWorksOnTheSubstreamTierToo();
        AHoldFailsTowardsKeepingTheFootage();

        Console.WriteLine("\n== Accounts and roles ==\n");

        APasswordVerifiesAndRolesCompare();
        ABadNameLooksExactlyLikeABadPassword();
        TheStampRevokesSessionsAndARoleChangeDoesNot();
        AnOldHashStillWorksAndIsUpgradedOnUse();
        GuessingGetsSlowerAndSuccessClearsIt();
        AnAddressThatKeepsFailingIsRefusedHoweverManyNamesItTries();
        AnApiOnlyBindingServesTheTokenCheckedApiAndNothingElse();
        ASuspendedAccountCannotSignIn();
        TheAccountStoreRoundTrips();
        ATokenActsAsItsAccountAndNeverOutranksIt();
        TheWebAppWillNotGoOnTheNetworkWithoutAccounts();
        APasswordIsNotPutOnTheNetworkInTheClear();
        ASecretFileIsRestrictedOnEveryPlatform();
        TheInstalledPathsAreWritableAndSeparate();
        APreviewMustNotBeWrongInTheReassuringDirection();
        AForwardIsOnlyVisibleFromOutsideTheRouter();
        ADnsRecordIsRewrittenOnlyWhenTwoAnswersDisagree();
        ALinkToACameraNeverCarriesItsCredential();
        ACameraSaysWhichCameraItIs();
        WeakPasswordsAndAmbiguousNamesAreRefused();
        NamesThatDifferOnlyInCaseAreTheSameAccount();

        Console.WriteLine("\n== Machine state ==\n");

        AHealthyFleetDoesNotLookLikeALeak();
        CpuIsARateAndTheFirstSampleHasNothingToRateAgainst();
        TheHostsOwnNumbersAreReadPerPlatform();
        AProcessCanBeSeenAndNotPriced();

        Console.WriteLine("\n== The event log ==\n");

        WhatWasDoneAndByWhomSurvivesTheRoundTrip();
        TheConsoleIsNotAnAccount();
        ARetentionChangeAtTheConsoleIsRecorded();
        RemovingACameraDoesNotStopItBeingRecorded();
        WhatBothSurfacesDoToThisSiteIsWrittenDownOnce();
        ALogCannotBeBrokenByTheThingItIsLogging();
        NothingSecretEverReachesTheLog();

        Console.WriteLine("\n== The web certificate ==\n");

        ACertificateNamesEveryWayThisMachineIsReached();
        TheFingerprintDoesNotChangeUnderneathSomebodyWhoCheckedIt();
        ACertificateIsKeptWhenThisMachineGainsAName();
        AnUnreadableCertificateIsReplacedRatherThanFatal();

        Console.WriteLine("\n== Export ==\n");

        AGapIsNeverClosedUpQuietly();
        ASplicedExportIsNotDescribedAsARange();
        AWindowCanBeTypedTheWayPeopleSayIt();
        AClipStillBeingRecordedCanBeExportedFromWhereItReallyBegan();
        AStampedExportSaysTheRightTime();

        Console.WriteLine("\n== Coming back after a reboot ==\n");

        AutostartRefusesAnInstallThatWouldRecordNothing();
        ABootEntryCarriesItsBindingAndRefusesOneThatWouldNotStart();
        AStartUpEntryArmedOverNothingIsAnEntryOverNothing();
        FfmpegIsCheckedRatherThanAssumed();

        Console.WriteLine("\n== Which build this is ==\n");

        AVersionStringIsReadRatherThanAssumed();
        ABuildThatCannotSayWhatItContainsMatchesNothing();
        ARecorderThatDoesNotSayIsNotARecorderThatAgrees();

        Console.WriteLine("\n== Pairing ==\n");

        TheTwoQrTablesAgreeWithEachOther();
        TheGeometryHasExactlyTheModulesTheCodewordsNeed();
        FormatAndVersionBitsSurviveTheirOwnBch();
        APairingPayloadReadsBackExactly();
        AShortAndALongPayloadReadBackToo();
        TooMuchForAnyQrSymbolIsRefused();
        ThePayloadIsTheContractThePhoneParses();

        Console.WriteLine("\n== The object tier ==\n");

        OneLinePerFrameIsWhatKeepsTheTwoSidesInStep();
        AHandshakeIsNotAFramesAnswer();
        RubbishOnStdoutCostsAFrameAndNotTheTier();
        BoxesComeBackAsFractionsOfTheFrame();
        AnEmptyClassListMeansAnythingCounts();
        ClassesMatchTheModelsSpellingNotOurs();
        SomethingBelowTheConfidenceFloorIsNotASubject();
        ASubjectInsideTheWindowOpensTheGate();
        ASubjectOlderThanTheWindowDoesNot();
        ADetectorThatHasNotAnsweredYetSuppressesNothing();
        ADetectorThatStoppedAnsweringSuppressesNothing();
        SeeingNothingAndSayingNothingAreOppositeVerdicts();
        WithNoDetectorConfiguredEveryCameraIsOff();
        NothingAboutTheObjectTierCanStopTheRecorderStarting();
        NFramesInIsNAnswersOutOverARealPipe();

        Console.WriteLine("\n== Clip archive ==\n");

        TheArchiveListsClipsWithAndWithoutAnIndexEntry();
        TheArchiveNarrowsByTimeOfDay();
        TheNewestFirstListingReadsOneDayPastItsLimit();
        AudioIsReadAndWrittenCorrectly();
        WhetherAnythingIsActuallyBeingRecorded();
        TheTimelineMeasuresSegmentsAndKeepsTheGaps();
        ADayWithClipsAndNoSubstreamIsStillADayWithFootage();
        StorageIsMeasuredAgainstRecordingTimeNotTheCalendar();

        Console.WriteLine("\n== Moving a camera ==\n");

        MovementIsReadOffTheCameraAndBoundedWhenItIsSent();
        ALockThatIsForbiddenIsNotALockThatIsBusy();

        Console.WriteLine("\n== Finding cameras ==\n");

        EachVendorAnswerIsReadForWhatItCarries();
        TheFindListIsOneRowPerCameraAndKnowsWhichAreAdded();

        Console.WriteLine("\n== Camera pages through OpenTrueView ==\n");

        ACameraPagePortOnlyExistsBesideASiteItsSessionReaches();
        ACameraNeverSeesOpenTrueViewsOwnCookies();
        ACameraPageIsKeptToItsOwnOrigin();

        Console.WriteLine("\n== Authenticator codes at sign-in ==\n");

        TheCodesAreTheStandardsCodes();
        ACodeWorksOnceAndRecoveryCodesOnceEach();
        EachSiteChoosesWhoMustGiveACode();

        Console.WriteLine("\n== A certificate for the site's own name ==\n");

        ThePhonePortKeepsTheCertificateItPinned();
        LetsEncryptsAnswersAreWorkedOutTheStandardWay();

        Console.WriteLine("\n== Indexing a closed clip ==\n");

        TheThumbnailIsTakenAtTheTrigger();
        TheRemuxTempCanNeverBeListedAsAClip();
        TheRemuxIsAStreamCopyAndNothingElse();
        AHeldClipIsNeverRewritten();
        AnUnreadableRemuxNeverReplacesTheClip();
        TheSwapPutsTheRemuxInPlaceAndCleansUp();
        ASwapOntoAMissingClipGivesUpCleanly();
        AFailedRemuxLeavesTheOriginalExactlyAsItWas();
        TheFragmentedFormIsReadOffTheFileItself();
        TheSurveyKnowsWhatToFixAndWhatToLeave();

        Console.WriteLine("\n== Pre-roll accuracy vs keyframe interval ==\n");
        Console.WriteLine("  GOP      requested   actual clip start   overshoot");
        Console.WriteLine("  -------  ----------  ------------------  ---------");
        foreach (var gopSeconds in new[] { 0.5, 1.0, 2.0, 4.0, 8.0 })
            MeasureOvershoot(gopSeconds);

        Console.WriteLine("\n== Memory cost of a 20s pre-roll ==\n");
        foreach (var (cams, mbps) in new[] { (8, 4.0), (16, 6.0), (32, 6.0) })
        {
            var perCam = 20 * mbps * 1_000_000 / 8 / 1024 / 1024;
            Console.WriteLine($"  {cams,2} cameras @ {mbps} Mbps   {perCam:0.0} MB each   {perCam * cams:0} MB total");
        }

        Console.WriteLine(_failures == 0 ? "\nAll checks passed." : $"\n{_failures} check(s) FAILED.");
        return _failures == 0 ? 0 : 1;
    }

    /// <summary>Feeds a synthetic 25fps H.264 stream into the buffer.</summary>
    private static (PreRollBuffer Buffer, DateTimeOffset Now) Fill(
        TimeSpan window, double gopSeconds, double seconds = 60, double fps = 25, double mbps = 6)
    {
        var buffer = new PreRollBuffer(window);
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var frameCount = (int)(seconds * fps);
        var gopFrames = Math.Max(1, (int)Math.Round(gopSeconds * fps));

        // Keyframes are roughly 5x a delta frame; the average has to hit the bitrate.
        var avgBytes = mbps * 1_000_000 / 8 / fps;
        var deltaBytes = (int)(avgBytes * gopFrames / (gopFrames - 1 + 5.0));
        var keyBytes = deltaBytes * 5;

        var now = start;
        for (var i = 0; i < frameCount; i++)
        {
            var isKey = i % gopFrames == 0;
            now = start.AddSeconds(i / fps);
            buffer.Add(new EncodedFrame(new byte[isKey ? keyBytes : deltaBytes], isKey, now));
        }

        return (buffer, now);
    }

    /// <summary>
    /// Emulation prevention, which cost a day of HEVC files being subtly malformed.
    ///
    /// An encoder inserts a 0x03 after any pair of zero bytes so a start code cannot appear inside
    /// a NAL. profile_tier_level is mostly zero bytes, so it is one of the likeliest places in the
    /// stream to carry one - and both <c>hvcC</c> and the RFC 6381 codec string copy those twelve
    /// bytes out by offset. Reading them raw shifted general_level_idc to zero in every H.265 file
    /// this recorder wrote, and nothing complained, because decoders read the real parameter sets
    /// from the arrays instead. A silent wrong answer is exactly what this check exists for.
    /// </summary>
    private static void EmulationPreventionIsUndoneBeforeFieldsAreRead()
    {
        // An HEVC SPS as `.23` really sends it: two header bytes, the vps_id byte, then a
        // profile_tier_level of Main profile, compatibility flags 60 00 00 00, constraint flags
        // 80 00 00 00 00 00 and level 0x78 - carrying the three 0x03s the encoder had to insert
        // because that record is nearly all zeros.
        byte[] nal =
        [
            0x42, 0x01,                                     // NAL header, type 33 (SPS)
            0x01,                                           // vps_id / max_sub_layers / nesting
            0x01, 0x60, 0x00, 0x00, 0x03, 0x00,             // profile, compat flags 60 00 00 00
            0x80, 0x00, 0x00, 0x03, 0x00, 0x00, 0x03, 0x00, // constraint flags 80 00 00 00 00 00
            0x78                                            // general_level_idc = 120, i.e. 4.0
        ];

        var body = BitReader.Unescape(nal, 2);

        Check("the emulation prevention bytes are gone", body.Length == 13,
            $"{body.Length} bytes from {nal.Length - 2}");

        // body[0] is vps_id/max_sub_layers/nesting; profile_tier_level is the twelve after it,
        // read exactly as hvcC and the codec string read it.
        var ptl = body.AsSpan(1, 12);

        Check("so the compatibility flags read as the camera meant them",
            ptl[0] == 0x01 && ptl[1] == 0x60 && ptl[2] == 0 && ptl[3] == 0 && ptl[4] == 0,
            string.Join(' ', ptl[..5].ToArray().Select(b => b.ToString("X2"))));

        Check("the constraint flags are not shifted", ptl[5] == 0x80 && ptl[6] == 0,
            string.Join(' ', ptl.Slice(5, 6).ToArray().Select(b => b.ToString("X2"))));

        Check("and general_level_idc is a level rather than zero", ptl[11] == 0x78, $"0x{ptl[11]:X2}");

        // Nothing to undo, nothing changed: the common case must survive the uncommon fix.
        byte[] clean = [0x42, 0x01, 0x01, 0x60, 0x11, 0x22, 0x33];
        Check("a NAL with nothing to unescape is copied verbatim",
            BitReader.Unescape(clean, 2).SequenceEqual(clean.Skip(2)));
    }

    /// <summary>
    /// The MP4 writer has two ways into length-prefixed form: rewriting the start codes of a
    /// frame that carries the depacketiser's NAL lengths, and scanning every byte of one that
    /// does not. They must write identical files, or which path a frame happened to take would
    /// change what lands on disk - and only one of the two is ever exercised by a live camera.
    /// </summary>
    private static void TheStartCodeRewriteWritesTheSameBytesAsTheScan()
    {
        // cam-20's real parameter sets, off a recorded segment.
        var sps = Convert.FromHexString("6742001ef405016c80");
        var pps = Convert.FromHexString("68ce3c80");

        // Two NALs behind four-byte start codes, exactly as the depacketiser lays a frame out.
        byte[] nal1 = [0x65, 0x11, 0x22, 0x00, 0x00, 0x03, 0x01, 0x99];
        byte[] nal2 = [0x41, 0x33, 0x44];

        var data = new byte[4 + nal1.Length + 4 + nal2.Length];
        data[3] = 1;
        nal1.CopyTo(data, 4);
        data[4 + nal1.Length + 3] = 1;
        nal2.CopyTo(data, 8 + nal1.Length);

        var at = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        byte[] Write(EncodedFrame frame)
        {
            var output = new MemoryStream();
            var writer = new Fmp4Writer(output, "H264", [sps, pps]);
            writer.WriteInitSegment();
            writer.WriteFragment([frame], nextRtpTimestamp: 3000);
            return output.ToArray();
        }

        var rewritten = Write(new EncodedFrame(data, true, at, 0, [nal1.Length, nal2.Length]));
        var scanned = Write(new EncodedFrame(data, true, at, 0));

        Check("the in-flight rewrite and the byte scan produce identical files",
            rewritten.AsSpan().SequenceEqual(scanned),
            $"{rewritten.Length} bytes vs {scanned.Length}");
    }

    private static void RetainsRoughlyTheWindow()
    {
        var (buffer, _) = Fill(TimeSpan.FromSeconds(20), gopSeconds: 2);
        var span = buffer.Span.TotalSeconds;

        // It holds at least the window, plus up to one extra GOP because it evicts whole GOPs.
        Check("retains at least the window", span >= 20, $"span={span:0.0}s");
        Check("does not hoard", span <= 20 + 2 + 0.5, $"span={span:0.0}s");
    }

    private static void AlwaysStartsOnAKeyframe()
    {
        var (buffer, now) = Fill(TimeSpan.FromSeconds(20), gopSeconds: 2);
        var ok = true;

        // Probe lots of arbitrary, deliberately non-aligned instants.
        for (var offset = 0.0; offset < 18; offset += 0.137)
        {
            var clip = buffer.Since(now.AddSeconds(-offset));
            if (clip.Count == 0 || !clip[0].IsKeyframe) { ok = false; break; }
        }

        Check("every extraction starts on a keyframe", ok);
    }

    private static void SurvivesRequestsOlderThanTheBuffer()
    {
        var (buffer, now) = Fill(TimeSpan.FromSeconds(10), gopSeconds: 2);
        var clip = buffer.Since(now.AddSeconds(-3600));

        Check("ancient request returns the oldest GOP, not nothing", clip.Count > 0 && clip[0].IsKeyframe);
    }

    private static void RespectsTheMemoryCeiling()
    {
        var buffer = new PreRollBuffer(TimeSpan.FromHours(1), maxBytes: 4 * 1024 * 1024);
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        for (var i = 0; i < 2000; i++)
            buffer.Add(new EncodedFrame(new byte[30_000], i % 50 == 0, start.AddSeconds(i / 25.0)));

        // The cap is enforced per whole GOP, so allow one GOP of slack over the ceiling.
        Check("honours the byte ceiling", buffer.Bytes <= 4 * 1024 * 1024 + 50 * 30_000,
            $"{buffer.Bytes / 1024 / 1024.0:0.0} MB");
    }

    /// <summary>
    /// A stream joined mid-GOP opens on delta frames whose keyframe was never held. They are
    /// undecodable, so they must not sit in memory once expired - and since the trim caches
    /// its eviction boundary rather than searching for it, the lead-in case is its own branch
    /// and gets its own check.
    /// </summary>
    private static void LeadInDeltasBeforeTheFirstKeyframeAreStillEvicted()
    {
        var buffer = new PreRollBuffer(TimeSpan.FromSeconds(10));
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        // Two seconds of orphaned deltas, then ordinary 2s GOPs for half a minute.
        for (var i = 0; i < 750; i++)
        {
            var isKey = i >= 50 && (i - 50) % 50 == 0;
            buffer.Add(new EncodedFrame(new byte[1000], isKey, start.AddSeconds(i / 25.0)));
        }

        var span = buffer.Span.TotalSeconds;
        Check("the orphaned lead-in is evicted once expired", span <= 10 + 2 + 0.5, $"span={span:0.0}s");

        var clip = buffer.Since(start.AddSeconds(-3600));
        Check("and what remains still starts on a keyframe", clip.Count > 0 && clip[0].IsKeyframe);
    }

    private static void MeasureOvershoot(double gopSeconds)
    {
        var (buffer, now) = Fill(TimeSpan.FromSeconds(30), gopSeconds, seconds: 90);

        // The trigger lands at an arbitrary moment; we ask for 10s of lead-in.
        var requested = now.AddSeconds(-10).AddMilliseconds(-370);
        var clip = buffer.Since(requested);

        var actual = clip[0].Utc;
        var overshoot = (requested - actual).TotalSeconds;

        Console.WriteLine($"  {gopSeconds,4:0.0}s    -10.37s     {(actual - now).TotalSeconds,7:0.00}s          " +
                          $"{overshoot,5:0.00}s");
    }

    // ------------------------------------------------------------------ pixel motion

    private static readonly PixelMotionOptions MotionDefaults = new();

    /// <summary>A flat grey frame at the detector's analysis size.</summary>
    private static byte[] Flat(byte level = 110)
    {
        var f = new byte[MotionDefaults.PixelCount];
        Array.Fill(f, level);
        return f;
    }

    /// <summary>Paints a rectangle, standing in for something in the scene.</summary>
    private static byte[] WithBlock(byte[] frame, int x, int y, int w, int h, byte level = 220)
    {
        var copy = (byte[])frame.Clone();

        for (var row = y; row < y + h && row < MotionDefaults.Height; row++)
            for (var col = x; col < x + w && col < MotionDefaults.Width; col++)
                copy[row * MotionDefaults.Width + col] = level;

        return copy;
    }

    /// <summary>Pushes enough frames to get past warm-up, then returns the differencer.</summary>
    private static FrameDifferencer Settled(byte[] background, PixelMotionOptions? options = null)
    {
        var differ = new FrameDifferencer(options ?? MotionDefaults);
        for (var i = 0; i <= MotionDefaults.WarmupFrames + 1; i++) differ.Push(background);
        return differ;
    }

    private static void IdenticalFramesAreNotMotion()
    {
        var bg = Flat();
        var r = Settled(bg).Push(bg);

        Check("an unchanging scene scores zero", !r.IsMotion && r.Score == 0);
    }

    private static void WarmupFramesNeverTrigger()
    {
        var differ = new FrameDifferencer(MotionDefaults);
        var bg = Flat();
        differ.Push(bg);

        // A wildly different second frame during warm-up must not fire. Decoders and camera
        // exposure settle over the first frames, and every recorder start would otherwise
        // produce a detection at the moment it connects.
        var triggered = false;
        for (var i = 0; i < MotionDefaults.WarmupFrames; i++)
            if (differ.Push(WithBlock(bg, 0, 0, 120, 80)).IsMotion) triggered = true;

        Check("warm-up frames cannot trigger", !triggered);
    }

    private static void APersonSizedObjectTriggers()
    {
        var bg = Flat();
        // ~8x22 of 160x90 - a person at moderate range, about 1.2% of the frame.
        var r = Settled(bg).Push(WithBlock(bg, 70, 40, 8, 22));

        Check("a person-sized object triggers", r.IsMotion, $"score {r.Score:P2}");
    }

    /// <summary>
    /// The case that set the default. A person crossing a wide 4K scene at distance occupies
    /// well under one percent of the picture once it is scaled to 160x90 - so a threshold
    /// chosen by eye at "about 1%" silently ignores exactly the subject the camera is there
    /// to catch. Roughly 0.3% of the frame has to count as motion.
    /// </summary>
    private static void ADistantObjectTriggersAtTheDefault()
    {
        var bg = Flat();
        var r = Settled(bg).Push(WithBlock(bg, 100, 30, 4, 12));   // ~0.33% of the frame

        Check("a distant person still triggers at the default threshold", r.IsMotion,
            $"score {r.Score:P2} vs threshold {MotionDefaults.AreaThreshold:P2}");
    }

    private static void SensorNoiseDoesNot()
    {
        var bg = Flat();
        var noisy = (byte[])bg.Clone();

        // Low-amplitude noise across the whole frame, below the per-pixel threshold. This is
        // what a real sensor does every frame in low light, and it must not read as motion or
        // every camera records all night.
        for (var i = 0; i < noisy.Length; i++)
            noisy[i] = (byte)(bg[i] + (i % 3) * 5 - 5);

        var r = Settled(bg).Push(noisy);

        Check("low-level sensor noise does not trigger", !r.IsMotion, $"score {r.Score:P2}");
    }

    // ------------------------------------------------------------------ detection zones

    /// <summary>A zone that ignores the bottom-right quarter, as cam-25's palm needs.</summary>
    private static PixelMotionOptions WithZone(params MotionRegion[] ignore) =>
        MotionDefaults with { IgnoreRegions = ignore };

    /// <summary>
    /// Pins the fix for a counter that could never move. Both detectors' inbound queues used
    /// DropOldest, whose TryWrite evicts silently and returns <b>true</b> - so FramesDropped was
    /// architecturally zero, and the eviction it hid discarded an <i>encoded</i> frame
    /// mid-queue, corrupting decode until the next IDR. Under Wait mode a full queue refuses at
    /// the door, the drop is counted, and feeding resumes only at a keyframe - so a stalled
    /// decoder costs detection latency, as the class doc has always claimed, never garbage
    /// frame differences.
    ///
    /// The exact counts pin the resync gate as well as the mode: capacity 120 for the pixel
    /// detector and 60 for the object tier, one slot taken by the opening keyframe, and every
    /// refused frame counted exactly once.
    /// </summary>
    private static void AStalledDetectorCountsItsDrops()
    {
        var now = DateTimeOffset.UtcNow;

        using var pixel = new PixelMotionDetector("h264");

        pixel.Push(new EncodedFrame([1], true, now));
        for (var i = 0; i < 200; i++) pixel.Push(new EncodedFrame([1], false, now));

        Check("a pixel detector whose queue is full counts what it dropped",
            pixel.FramesDropped == 81, $"{pixel.FramesDropped} dropped, wanted 200 - 119 = 81");

        var before = pixel.FramesDropped;
        pixel.Push(new EncodedFrame([1], true, now));

        Check("a keyframe against a still-full queue is counted too, never half-fed",
            pixel.FramesDropped == before + 1, $"{pixel.FramesDropped} against {before}");

        using var objects = new ObjectDetector("h264", new AiOptions());

        objects.Push(new EncodedFrame([1], true, now));
        for (var i = 0; i < 100; i++) objects.Push(new EncodedFrame([1], false, now));

        Check("the object detector counts its drops the same way",
            objects.FramesDropped == 41, $"{objects.FramesDropped} dropped, wanted 100 - 59 = 41");
    }

    private static void ARegionRoundTripsThroughText()
    {
        var ok = MotionRegion.TryParse("0.563,0.556,0.313,0.444", out var r, out _);
        var again = MotionRegion.TryParse(r.Format(), out var r2, out _);

        Check("a region survives being written down and read back",
            ok && again && r == r2, $"{r.Format()} -> {r2.Format()}");
    }

    private static void AMalformedRegionIsRefusedRatherThanGuessed()
    {
        var three = MotionRegion.TryParse("0.5,0.5,0.5", out _, out var p1);
        var words = MotionRegion.TryParse("bottom right", out _, out var p2);
        var flat = MotionRegion.TryParse("0.5,0.5,0,0.4", out _, out var p3);

        Check("three numbers is not a region", !three, p1);
        Check("words are not a region", !words, p2);
        Check("a region with no area is refused", !flat, p3);
    }

    /// <summary>
    /// Dragging a rectangle off the edge of a picture means "to the edge", which is what anybody
    /// drawing one intends. Refusing it would make the commonest gesture in the editor an error.
    /// </summary>
    private static void ARegionOffTheEdgeIsClampedNotRefused()
    {
        var ok = MotionRegion.TryParse("0.8,0.8,0.5,0.5", out var r, out var problem);

        Check("a region drawn past the edge is clamped to it",
            ok && Math.Abs(r.Right - 1) < 1e-9 && Math.Abs(r.Bottom - 1) < 1e-9,
            ok ? r.Format() : problem);
    }

    /// <summary>
    /// The point of the whole feature: something moving inside the zone does not trigger.
    /// Sized well above the threshold so this cannot pass by being too small to matter.
    /// </summary>
    private static void AZoneIgnoresWhatIsInsideIt()
    {
        var bg = Flat();

        // 1.9% of the frame: comfortably over the 0.25% trigger and deliberately under the 3%
        // floor where the lighting test takes over, so this measures the zone and nothing else.
        var moved = WithBlock(bg, 130, 70, 20, 14);

        var without = Settled(bg).Push(moved);
        var with = Settled(bg, WithZone(new MotionRegion(0.75, 0.66, 0.25, 0.34))).Push(moved);

        Check("without a zone, a change in the corner is motion",
            without.IsMotion, $"score {without.Score:P2}");

        Check("with a zone over that corner, the same change is not",
            !with.IsMotion && with.Score == 0, $"score {with.Score:P2}");
    }

    private static void AZoneChangesNothingOutsideIt()
    {
        var bg = Flat();
        var moved = WithBlock(bg, 20, 20, 8, 6);   // top-left, well away from the zone

        var without = Settled(bg).Push(moved);
        var with = Settled(bg, WithZone(new MotionRegion(0.75, 0.66, 0.25, 0.34))).Push(moved);

        Check("a subject outside the zone still triggers",
            with.IsMotion, $"score {with.Score:P2}");

        Check("and scores exactly what it did before the zone existed",
            Math.Abs(with.Score - without.Score) < 1e-12,
            $"{without.Score:P3} -> {with.Score:P3}");
    }

    /// <summary>
    /// The denominator decision, pinned. Measuring the trigger against the watched area instead
    /// of the whole frame would make every threshold quietly stricter the moment a zone was
    /// added - so adding a zone would change the camera's behaviour in the part of the scene it
    /// was supposed to leave alone. A person is 0.33% of the picture because of where they are
    /// standing, not because of how much of the picture anybody is watching.
    /// </summary>
    private static void TheThresholdKeepsItsMeaningWhenAZoneIsAdded()
    {
        var bg = Flat();

        // 0.33% of the frame - a person at moderate distance, the case the default exists for.
        var distant = WithBlock(bg, 20, 20, 4, 12);

        var half = Settled(bg, WithZone(new MotionRegion(0.5, 0, 0.5, 1))).Push(distant);
        var none = Settled(bg).Push(distant);

        Check("a distant person scores the same with half the picture ignored",
            Math.Abs(half.Score - none.Score) < 1e-12 && half.IsMotion,
            $"{none.Score:P2} vs {half.Score:P2}");
    }

    /// <summary>
    /// The trap on the other side of that decision, and the one that would have gone unnoticed.
    /// The whole-frame lighting ceiling is 70%; mask 40% of the picture and a dusk transition
    /// that changes every remaining pixel is only 60% of the <i>frame</i>, so it would sail
    /// through as motion on exactly the cameras somebody had just tuned. It has to be measured
    /// against what is being watched.
    /// </summary>
    private static void DuskIsStillSuppressedUnderAZone()
    {
        var bg = Flat(90);
        var lit = Flat(200);

        var zone = WithZone(new MotionRegion(0, 0, 0.4, 1));   // 40% of the picture ignored
        var r = Settled(bg, zone).Push(lit);

        Check("dusk is still suppressed when a zone hides part of the frame",
            r.Suppressed && !r.IsMotion, $"score {r.Score:P0}, reason: {r.Reason}");
    }

    private static void AZoneCoveringEverythingIsRefused()
    {
        var config = new OpenTrueViewConfig
        {
            Cameras =
            [
                new CameraConfig
                {
                    Id = "cam-blind", Host = "10.0.0.1",
                    Record = new ProfileRef { Uri = "rtsp://10.0.0.1/main" },
                    Tuning = new RecordingOverrides { MotionIgnore = [new MotionRegion(0, 0, 1, 1)] }
                }
            ]
        };

        var problems = config.Validate();

        Check("a zone covering the whole picture is a validation failure",
            problems.Any(p => p.Contains("whole picture")),
            problems.Count > 0 ? problems[0] : "no problem reported");
    }

    private static void AnEmptyZoneWatchesEverything()
    {
        var mask = Mask.Build([], 160, 90);

        Check("no zone means every pixel is watched",
            !mask.Any && mask.WatchedPixels == 160 * 90, $"{mask.WatchedPixels} watched");
    }

    /// <summary>
    /// The instrument the zone is aimed with. A map that pointed at the wrong corner would be
    /// worse than no map, because it reads as measurement.
    /// </summary>
    private static void TheMapFindsWhereTheChangeIs()
    {
        var map = new MotionMap(MotionDefaults);
        var bg = Flat();

        // Something flickering in the bottom-right, and nothing anywhere else.
        for (var i = 0; i < 20; i++)
            map.Add(i % 2 == 0 ? WithBlock(bg, 120, 60, 30, 25) : bg);

        var suggestion = map.Suggest();

        Check("the map suggests the corner the change was actually in",
            suggestion is not null && suggestion.X > 0.5 && suggestion.Y > 0.4,
            suggestion?.Format() ?? "nothing suggested");

        Check("and reports that region carries almost all of the change",
            suggestion is not null && map.ShareIn(suggestion) > 0.9,
            suggestion is null ? "-" : $"{map.ShareIn(suggestion):P0}");

        // The trap this nearly walked into on the live fleet: a vehicle crossing a car park is a
        // huge share of the change and almost none of the time. Offering a zone over it masks
        // the part of the scene the camera exists to watch, and nothing afterwards looks wrong.
        var passing = new MotionMap(MotionDefaults);
        for (var i = 0; i < 60; i++)
        {
            // Still for most of the sample, then something large crosses the top-left briefly.
            var moving = i is >= 20 and < 26;
            passing.Add(moving && i % 2 == 0 ? WithBlock(bg, 5 + i, 5, 30, 25) : bg);
        }

        Check("a large change that only happens briefly is not offered as a zone",
            passing.Suggest() is null, passing.Suggest()?.Format() ?? "none");

        // Change spread evenly is not a zone problem, and offering one would be advising
        // somebody to blind the camera a bit at a time.
        var even = new MotionMap(MotionDefaults);
        var rng = new Random(1);
        for (var i = 0; i < 20; i++)
        {
            var f = (byte[])bg.Clone();
            for (var j = 0; j < f.Length; j++) f[j] = (byte)(110 + (rng.Next(2) == 0 ? 40 : 0));
            even.Add(f);
        }

        Check("evenly spread change suggests no zone at all",
            even.Suggest() is null, even.Suggest()?.Format() ?? "none");
    }

    /// <summary>
    /// Pins the fix for the frozen-snapshot bug. Appends stop once the replay buffer is full,
    /// and the diff used to read <c>_frames[^2]</c> - so past that point every frame was scored
    /// against a snapshot from the moment the buffer filled, and anything that had changed
    /// since (a car that parked, a shadow that moved) read as changing in every single frame.
    /// That clears the persistence bar, which turns the map's own car-park protection against
    /// it: a long sample could suggest a zone over the one thing that had merely arrived.
    /// Documented 45-90s samples never hit it; a five-minute one did.
    /// </summary>
    private static void TheMapKeepsDiffingFrameToFrameAfterItsBufferFills()
    {
        var bg = Flat();
        var parked = WithBlock(bg, 120, 60, 30, 25);

        var map = new MotionMap(MotionDefaults, keepFrames: 10);

        for (var i = 0; i < 10; i++) map.Add(bg);      // fills the replay buffer
        map.Add(parked);                               // something arrives - one real change
        var atArrival = map.ChangedPixels;

        for (var i = 0; i < 40; i++) map.Add(parked);  // and then sits there

        Check("the report says frames fell off the replay buffer",
            map.Truncated, map.Truncated ? "marked" : "not marked");

        Check("past the buffer, a thing that changed once and sat still is one change, not forty",
            map.ChangedPixels == atArrival,
            $"{map.ChangedPixels} changed pixels against {atArrival} at arrival");

        Check("so a parked object is not offered as a zone",
            map.Suggest() is null, map.Suggest()?.Format() ?? "none");
    }

    private static void ALightingChangeIsSuppressed()
    {
        var bg = Flat(90);
        var lit = Flat(200);   // the whole frame jumps - IR cut filter, or a security light

        var r = Settled(bg).Push(lit);

        Check("a whole-frame lighting change is suppressed, not recorded",
            r.Suppressed && !r.IsMotion, $"score {r.Score:P0}");
    }


    /// <summary>
    /// The partial case: a light over part of the view, which the 70% whole-frame ceiling never
    /// sees. On this fleet it is cam-23, dimming a parking deck every 231 seconds all night for
    /// about 28 minutes of 4K an hour, and cam-29 and cam-30 at dusk over a quarter to a half of
    /// the frame each.
    ///
    /// Both halves of the rule are pinned here, because either one alone is wrong: a change is
    /// only lighting if it is one-signed <i>and</i> the scene is still again by the next frame.
    /// </summary>
    private static void APartialLightingChangeIsSuppressed()
    {
        var bg = Flat(140);
        var dimmed = WithBlock(bg, 10, 10, 60, 20, 112);   // 8.3% of the frame, scaled to 0.8x

        var differ = Settled(bg);

        var held = differ.Push(dimmed);

        Check("a large one-signed change is held rather than judged on the spot",
            !held.IsMotion && !held.Suppressed, held.Reason);

        var verdict = differ.Push(dimmed);   // nothing has changed since, so the scene is still

        Check("a region that dims and then stays put is lighting, not motion",
            verdict.Suppressed && !verdict.IsMotion, verdict.Reason);
    }

    /// <summary>
    /// The case that makes the one-signed test dangerous on its own, and the reason the verdict
    /// is held for a frame: something pale arriving in a dark scene brightens everything it
    /// covers and darkens nothing, so it looks exactly like a lamp until it moves again.
    /// </summary>
    private static void APaleObjectThatKeepsMovingStillTriggers()
    {
        var bg = Flat(140);
        var differ = Settled(bg);

        differ.Push(WithBlock(bg, 10, 10, 60, 20, 230));           // arrives: large, one-signed
        var moved = differ.Push(WithBlock(bg, 22, 10, 60, 20, 230)); // and then moves on

        Check("a pale object that keeps moving still triggers, one frame late",
            moved.IsMotion && !moved.Suppressed, moved.Reason);
    }

    /// <summary>
    /// The safety argument, and the only one that really matters here. Nothing the size of a
    /// subject is ever put to the lighting test at all: a person at moderate distance is 0.33%
    /// of the frame and close up is 1.22%, against a floor of 3%. So the worst a mistuned
    /// lighting rule can do is decline to suppress something.
    /// </summary>
    private static void ASubjectSizedChangeIsNeverHeld()
    {
        var bg = Flat(140);
        var person = WithBlock(bg, 10, 10, 12, 12, 40);   // 1% of the frame, and one-signed

        var r = Settled(bg).Push(person);

        Check("a subject-sized change triggers at once, however one-signed it is",
            r.IsMotion && !r.Suppressed, $"score {r.Score:P2}");
    }

    /// <summary>
    /// A light changing in a scene that was already moving is not worth suppressing: the clip is
    /// open either way, so there is nothing to save and a subject to risk.
    /// </summary>
    private static void LightingInAnAlreadyMovingSceneIsNotSuppressed()
    {
        var bg = Flat(140);
        var differ = Settled(bg);

        var moving = WithBlock(bg, 100, 60, 20, 20, 210);
        differ.Push(moving);                                        // something is already moving

        var thenDimmed = WithBlock(moving, 10, 10, 60, 20, 112);
        var r = differ.Push(thenDimmed);

        Check("a lighting change during motion is left alone", r.IsMotion && !r.Suppressed, r.Reason);
    }

    // ------------------------------------------------------------------ event classification

    /// <summary>
    /// The regression this exists for: a live run against `.22` recorded 46 MB in seventy
    /// seconds because Hikvision publishes processor usage and reboot times down the same
    /// PullPoint subscription as its detectors, and every one of them was treated as motion.
    /// A 4K camera recording continuously while nothing happens fills a disk in days.
    /// </summary>
    private static void StatusTopicsNeverTrigger()
    {
        string[] statusTopics =
        [
            "tns1:Monitoring/ProcessorUsage",
            "tns1:Monitoring/OperatingTime/LastReset",
            "tns1:Monitoring/OperatingTime/LastReboot",
            "tns1:Monitoring/OperatingTime/LastClockSynchronization",
            "tns1:Device/HardwareFailure/StorageFailure",
            "tns1:Device/Trigger/Relay",
            "tns1:Media/ProfileChanged",
            "tns1:Recording/JobState"
        ];

        var leaked = statusTopics.Where(t => EventTopics.IsRecordable(t)).ToList();

        Check("camera status topics do not trigger clips", leaked.Count == 0,
            leaked.Count == 0 ? $"{statusTopics.Length} checked" : string.Join(", ", leaked));
    }

    /// <summary>
    /// The other side of the same coin. Over-filtering is quieter and just as bad: the camera
    /// looks healthy, the disk stays empty, and nobody finds out until they need the footage.
    /// These are the topic names the surveyed fleet actually emits.
    /// </summary>
    private static void DetectorTopicsDoTrigger()
    {
        string[] detectorTopics =
        [
            "tns1:VideoSource/MotionAlarm",
            "tns1:RuleEngine/CellMotionDetector/Motion",
            "tns1:RuleEngine/FieldDetector/ObjectsInside",
            "tns1:RuleEngine/LineDetector/Crossed",
            "tns1:RuleEngine/TamperDetector/Tamper",
            "tns1:RuleEngine/MyRuleDetector/FaceDetect",
            "tns1:RuleEngine/CrossLineDetection/Crossed",
            "tns1:Device/Trigger/DigitalInput"
        ];

        var missed = detectorTopics.Where(t => !EventTopics.IsRecordable(t)).ToList();

        Check("detector topics still trigger clips", missed.Count == 0,
            missed.Count == 0 ? $"{detectorTopics.Length} checked" : string.Join(", ", missed));
    }

    /// <summary>
    /// ONVIF replays the current value of every property when a subscription opens, and the
    /// event pump re-subscribes on purpose whenever a camera drops it. Without this, every
    /// reconnect would fire a clip off stale state - and `.17` reconnects a lot.
    /// </summary>
    private static void InitialStateIsNotAnEvent()
    {
        var snapshot = new CameraEvent(DateTimeOffset.UtcNow, "tns1:RuleEngine/CellMotionDetector/Motion",
            new Dictionary<string, string>(), new Dictionary<string, string> { ["IsMotion"] = "true" },
            "Initialized");

        var real = snapshot with { PropertyOperation = "Changed" };

        Check("the subscribe-time property dump is ignored", snapshot.IsInitialState);
        Check("a genuine change is not", !real.IsInitialState);
    }

    private static void ConfiguredTopicsOverrideTheDefault()
    {
        string[] configured = ["DetectedSound"];

        Check("a configured topic triggers even though the default would not",
            EventTopics.IsRecordable("tns1:AudioAnalytics/Audio/DetectedSound", configured));

        Check("and a configured allowlist excludes everything else",
            !EventTopics.IsRecordable("tns1:RuleEngine/CellMotionDetector/Motion", configured));
    }

    // ------------------------------------------------------------------ config

    // ---------------------------------------------------------------- trigger audit
    //
    // The behaviour under test is a judgement about a camera, made from evidence, that changes
    // what gets recorded. Both directions of being wrong are expensive: condemn a working
    // detector and every camera on the fleet ends up running pixel detection it does not need;
    // acquit a dead one and that camera records nothing, which is the failure this exists to end.

    private static readonly DateTimeOffset Start = new(2026, 8, 19, 12, 0, 0, TimeSpan.Zero);

    private static TriggerAudit NewAudit() => new(Start) { Grace = TimeSpan.FromMinutes(10) };

    private static void AWorkingDetectorEndsObservation()
    {
        var audit = NewAudit();
        audit.RecordOnvif();

        var finding = audit.Assess(Start + TimeSpan.FromSeconds(30));

        // Immediately, and without waiting out the grace period: a detector that has fired is
        // real, and there is nothing left to check.
        Check("a camera that reports motion is believed at once",
            finding?.Verdict == TriggerVerdict.OnvifWorks);
        Check("and its observer is stood down", !audit.StillObserving);
        Check("without promoting pixel detection to a trigger", !audit.PixelTriggersClips);
    }

    private static void ASilentDetectorIsCaughtAndTheObserverPromoted()
    {
        var audit = NewAudit();
        var at = Start;

        // The camera's event service is answering throughout - it simply never mentions any of
        // this. That is what makes the verdict about its detector rather than about its plumbing.
        audit.RecordEventServiceAnswered();

        // Three separate occasions, well apart, none of them reported by the camera.
        for (var i = 0; i < 3; i++)
        {
            at = Start + TimeSpan.FromMinutes(4 * i);
            for (var frame = 0; frame < 12; frame++) audit.RecordPixel(at + TimeSpan.FromSeconds(frame * 0.25));
        }

        Check("a burst of motion frames counts as one occasion, not twelve", audit.PixelBursts == 3,
            $"bursts={audit.PixelBursts}");

        var finding = audit.Assess(Start + TimeSpan.FromMinutes(11));

        Check("a camera that reported none of it is called out",
            finding?.Verdict == TriggerVerdict.OnvifSilent);
        Check("and pixel detection starts cutting clips", audit.PixelTriggersClips);
        Check("and the advice is to pin pixel mode", finding?.Message.Contains("advertisement") == true);
    }

    /// <summary>
    /// The same symptom, a different fault, and very nearly the opposite remedy - found by the
    /// first soak, where `.17` was condemned in identical words to `.21` and `.22` despite never
    /// having answered a single poll. Pinning pixel mode on a camera whose event service was
    /// merely unreachable would mask its detector for good, on the strength of one bad night.
    /// </summary>
    private static void ACameraThatNeverAnsweredIsNotAccusedOfLying()
    {
        var audit = NewAudit();
        for (var i = 0; i < 3; i++) audit.RecordPixel(Start + TimeSpan.FromMinutes(4 * i));

        var finding = audit.Assess(Start + TimeSpan.FromMinutes(11));

        Check("a camera whose event service never answered is a different verdict",
            finding?.Verdict == TriggerVerdict.OnvifUnreachable);
        Check("pixel detection still takes over, because recording nothing is worse",
            audit.PixelTriggersClips);
        Check("but it is named as a camera to fix, not one to pin",
            finding?.Message.Contains("power-cycle") == true &&
            finding?.Message.Contains("would only hide it") == true);
    }

    /// <summary>
    /// The correction the first soak forced. `.22` was condemned at 16:32 and its own detector
    /// fired at 16:35, going on to fire 48 times overnight; `.21` was condemned at 16:21 and fired
    /// at 16:35, five times in twelve hours. Both are real detectors that report *sparsely*, which
    /// inside a short window is indistinguishable from a dead one - and the run then printed
    /// "working" at the end, hiding both the earlier verdict and the fact that pixel detection had
    /// been cutting their clips all night.
    /// </summary>
    private static void AVerdictIsWithdrawnWhenTheDetectorFiresLate()
    {
        var audit = NewAudit();
        audit.RecordEventServiceAnswered();

        for (var i = 0; i < 3; i++) audit.RecordPixel(Start + TimeSpan.FromMinutes(10 * i));

        var condemned = audit.Assess(Start + TimeSpan.FromMinutes(31));
        Check("a camera with no reported motion is still condemned after the grace",
            condemned?.Verdict == TriggerVerdict.OnvifSilent);

        // Three minutes later, as `.22` did.
        audit.RecordOnvif();
        var recant = audit.Assess(Start + TimeSpan.FromMinutes(34));

        Check("and the verdict is withdrawn the moment its detector fires",
            recant?.Verdict == TriggerVerdict.OnvifLate, recant?.Verdict.ToString());

        Check("the advice to pin it is withdrawn with it",
            recant?.Message.Contains("do not pin it") == true);

        Check("but pixel detection stays on, because recording more is the safe failure",
            audit.PixelTriggersClips);

        Check("and the run summary can tell this from a camera that simply worked", audit.Recanted);
        Check("said once, not once a minute", audit.Assess(Start + TimeSpan.FromMinutes(40)) is null);
    }

    private static void OneBurstIsNotEnoughToCondemnACamera()
    {
        var audit = NewAudit();
        audit.RecordPixel(Start + TimeSpan.FromMinutes(1));

        Check("one unreported occasion is not yet a verdict",
            audit.Assess(Start + TimeSpan.FromMinutes(30)) is null);
        Check("so the camera's own detector is still the trigger", !audit.PixelTriggersClips);
    }

    private static void AVerdictIsStatedOnce()
    {
        var audit = NewAudit();
        for (var i = 0; i < 3; i++) audit.RecordPixel(Start + TimeSpan.FromMinutes(4 * i));

        var first = audit.Assess(Start + TimeSpan.FromMinutes(11));
        var again = audit.Assess(Start + TimeSpan.FromMinutes(12));
        var later = audit.Assess(Start + TimeSpan.FromHours(9));

        // Assess runs once a minute for as long as the recorder runs. A verdict repeated every
        // minute until morning is noise, and noise is how the real line gets missed.
        Check("a verdict is reported once and not restated",
            first is not null && again is null && later is null);
    }

    private static void AQuietSceneIsNotAFault()
    {
        var audit = NewAudit();

        Check("nothing moving is not yet worth mentioning",
            audit.Assess(Start + TimeSpan.FromHours(1)) is null);

        var finding = audit.Assess(Start + TimeSpan.FromHours(7));

        Check("but an untested detector is said plainly after a long quiet spell",
            finding?.Verdict == TriggerVerdict.NothingMoved);
        Check("and a still scene never condemns the camera", !audit.PixelTriggersClips);
    }

    /// <summary>
    /// Every setting says what it does to a running recorder, and every setting it says that
    /// about is one <c>config set</c> really accepts.
    ///
    /// <para><b>Why this is driven rather than inspected.</b> The same fact - can a running
    /// recorder be told about this, or must it be restarted - is needed by the recorder, by
    /// <c>config set</c> and by the settings page. Three copies of one fact is exactly the shape
    /// that let the built-in post-roll be 30 in one table and 10 in another for months, each copy
    /// right where it was read. So there is one table, and <c>config set</c> consults it as its
    /// vocabulary: a case added to either switch is unreachable until the table knows the key.</para>
    ///
    /// <para>That gate makes one direction structural. This check covers the other one, which it
    /// cannot: a key sitting in the table with no case behind it would pass the gate and then
    /// fall out of the switch as "unknown", and nothing but actually running it would notice.</para>
    /// </summary>
    private static void EverySettingSaysWhatItDoesToARunningRecorder()
    {
        // A plausible value per key. Doubles as a validation pass: every one of these has to
        // survive Validate() as well as be recognised.
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["storage.root"] = Path.Combine(Path.GetTempPath(), "otv-selftest-root"),
            ["storage.retentiondays"] = "30",
            ["storage.continuousretentiondays"] = "14",
            ["storage.minfreegb"] = "20",
            ["defaults.preroll"] = "10",
            ["defaults.postroll"] = "10",
            ["defaults.mergewindow"] = "20",
            ["defaults.maxclipminutes"] = "10",
            ["defaults.continuous"] = "false",
            ["defaults.segmentminutes"] = "5",
            ["name"] = "Loading dock",
            ["host"] = "192.168.20.22",
            ["username"] = "admin",
            ["enabled"] = "true",
            ["preroll"] = "10",
            ["postroll"] = "10",
            ["mergewindow"] = "20",
            ["maxclipminutes"] = "10",
            ["segmentminutes"] = "5",
            ["continuous"] = "false",
            ["recordaudio"] = "false",
            ["listenaudio"] = "false",
            ["talkaudio"] = "false",
            ["ptzcontrol"] = "false",
            ["ptzpower"] = "3",
            ["motionmode"] = "pixel",
            ["motionthreshold"] = "0.0025",
            ["motionignore"] = "0.5,0.5,0.25,0.25",
            ["aimode"] = "off",
            ["objectclasses"] = "Human",
            ["triggertopics"] = "auto",
            ["clockmanual"] = "true",
            ["clockreadonly"] = "false"
        };

        var missing = LiveTunable.Keys.Keys.Where(k => !values.ContainsKey(k)).ToList();
        Check("every settable key has a value to try in this check", missing.Count == 0,
            missing.Count == 0 ? null : string.Join(", ", missing));

        var path = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}.json");
        var previous = Environment.GetEnvironmentVariable("OPENTRUEVIEW_CONFIG");
        var stdout = Console.Out;
        var stderr = Console.Error;

        try
        {
            new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = Path.Combine(Path.GetTempPath(), "otv-selftest-root") },
                Cameras =
                {
                    new CameraConfig
                    {
                        Id = "cam-22", Name = "Loading dock", Host = "192.168.20.22",
                        Username = "admin", Password = Secret.Plain(""),
                        Record = new ProfileRef { Uri = "rtsp://x/1", Codec = "H265", Width = 3840, Height = 2160, Fps = 6, GovLength = 16 },
                        View = new ProfileRef { Uri = "rtsp://x/2", Codec = "H265", Width = 640, Height = 360, Fps = 6, GovLength = 6 }
                    }
                }
            }.Save(path);

            Environment.SetEnvironmentVariable("OPENTRUEVIEW_CONFIG", path);

            // config set talks to a person; this check is not that person.
            Console.SetOut(TextWriter.Null);
            Console.SetError(TextWriter.Null);

            var refused = new List<string>();
            foreach (var (key, effect) in LiveTunable.Keys)
            {
                if (!values.TryGetValue(key, out var value)) continue;

                // Site keys carry their section in the name; everything else is per camera.
                var args = key.Contains('.')
                    ? new[] { "config", "set", key, value }
                    : ["config", "set", "cam-22", key, value];

                int code;
                try { code = ConfigCommands.RunAsync(args, CancellationToken.None).GetAwaiter().GetResult(); }
                catch (Exception ex) { code = -1; refused.Add($"{key} threw {ex.GetType().Name}"); continue; }

                if (code != 0) refused.Add($"{key} ({effect}) returned {code}");
            }

            Console.SetOut(stdout);
            Console.SetError(stderr);

            Check("every key the table describes is one config set really accepts",
                refused.Count == 0, refused.Count == 0 ? null : string.Join("; ", refused));

            // The gate itself, from the other side.
            Console.SetOut(TextWriter.Null);
            Console.SetError(TextWriter.Null);
            var unknownSite = ConfigCommands.RunAsync(["config", "set", "storage.nosuchthing", "1"], CancellationToken.None)
                .GetAwaiter().GetResult();
            var unknownCam = ConfigCommands.RunAsync(["config", "set", "cam-22", "nosuchthing", "1"], CancellationToken.None)
                .GetAwaiter().GetResult();
            Console.SetOut(stdout);
            Console.SetError(stderr);

            Check("a key the table does not know is refused rather than guessed at",
                unknownSite == 2 && unknownCam == 2, $"site {unknownSite}, camera {unknownCam}");
        }
        finally
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            Environment.SetEnvironmentVariable("OPENTRUEVIEW_CONFIG", previous);
            try { File.Delete(path); } catch { }
        }

        // The judgement calls, pinned individually. These are the ones where being wrong is
        // expensive in a direction nothing else would catch.
        Check("a threshold is live - it is a number compared per frame",
            LiveTunable.IsLive("motionThreshold"));
        Check("a detection zone is live - it is one mask, rebuilt in place",
            LiveTunable.IsLive("motionIgnore"));
        // The one key whose answer is not the same on every camera, and the checks that keep it
        // from being rounded to whichever answer is true more often. Asked without a camera it
        // must never come back live - that is the direction that would tell a site no restart was
        // needed and leave the tier silently never started.
        Check("aiMode is answered per camera, not once for the fleet",
            LiveTunable.EffectOf("aiMode") == SettingEffect.PerCamera);
        Check("and with no camera to ask, it needs a restart",
            LiveTunable.EffectOf("aiMode", null) == SettingEffect.NeedsRestart
            && !LiveTunable.IsLive("aiMode"));
        Check("live on a camera whose substream a detector could read",
            LiveTunable.EffectOf("aiMode", new CameraFacts(true)) == SettingEffect.Live);
        Check("and needing a restart on one whose substream nothing is pulling",
            LiveTunable.EffectOf("aiMode", new CameraFacts(false)) == SettingEffect.NeedsRestart);

        // A conditional answer that could not say why would be the worst version of this: the
        // same edit is instant on thirteen of this fleet's fourteen cameras, so the exception has
        // to name itself or it reads as a broken feature.
        Check("and saying why, but only where the answer really was the camera's",
            LiveTunable.WhyNotLive("aiMode", new CameraFacts(false)) is { Length: > 0 }
            && LiveTunable.WhyNotLive("aiMode", new CameraFacts(true)) is null
            && LiveTunable.WhyNotLive("recordAudio", new CameraFacts(false)) is null);

        // The two halves of the conditional bucket, checked against each other the same way Live
        // and Applied are: a key marked PerCamera with no condition would resolve to "restart"
        // for ever and nobody would know why, and a condition against a key the table does not
        // call PerCamera is a rule that is never consulted.
        var conditional = LiveTunable.Keys.Where(k => k.Value == SettingEffect.PerCamera)
                                          .Select(k => k.Key)
                                          .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Check("every per-camera key names the fact it turns on, and every such fact names a key",
            conditional.SetEquals(LiveTunable.Conditional),
            string.Join(", ", conditional.Except(LiveTunable.Conditional, StringComparer.OrdinalIgnoreCase)
                                         .Concat(LiveTunable.Conditional.Except(conditional, StringComparer.OrdinalIgnoreCase))));

        // Each of these would be a lie in the dangerous direction: a site told no restart was
        // needed, and a setting silently never in force.
        Check("recording audio needs a restart - it is a second RTP track",
            LiveTunable.EffectOf("recordAudio") == SettingEffect.NeedsRestart);
        Check("the motion mode needs a restart - it changes which detectors exist",
            LiveTunable.EffectOf("motionMode") == SettingEffect.NeedsRestart);
        Check("the footage root needs a restart - open handles into a tree",
            LiveTunable.EffectOf("storage.root") == SettingEffect.NeedsRestart);

        // The bucket that stops a rename telling somebody to restart their NVR.
        Check("a camera's name is nothing a running recorder reads",
            LiveTunable.EffectOf("name") == SettingEffect.NotTheRecorder);

        // Unsure must round towards the restart, never away from it.
        Check("an unclassified key is assumed to need a restart",
            LiveTunable.EffectOf("something-nobody-has-classified") == SettingEffect.NeedsRestart);

        // The join between what the table advertises and what the recorder can actually do.
        // Advertised-but-not-applied is the dangerous direction - a site told no restart was
        // needed, and a setting that silently never took effect - and applied-but-not-advertised
        // means a change that lands while the tool tells somebody to restart for it.
        //
        // The conditional bucket counts as advertised. Something does apply aiMode - what varies
        // is the camera, not whether it is wired up - so leaving it out here would make the join
        // fail the moment it was implemented, which is the wrong way round for a check whose job
        // is to fail when it is *not*.
        var advertised = LiveTunable.Keys.Where(k => k.Value is SettingEffect.Live or SettingEffect.PerCamera)
                                         .Select(k => k.Key)
                                         .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Against the aggregate rather than against one holder: there are two now - the
        // per-camera one and the site-wide retention one - and a union assembled here in the test
        // would be a place to forget the third.
        var applies = LiveTunable.Applied;

        var advertisedNotApplied = advertised.Except(applies, StringComparer.OrdinalIgnoreCase).ToList();
        var appliedNotAdvertised = applies.Except(advertised, StringComparer.OrdinalIgnoreCase).ToList();

        Check("every setting advertised as live is one something actually applies",
            advertisedNotApplied.Count == 0,
            advertisedNotApplied.Count == 0 ? null : string.Join(", ", advertisedNotApplied));

        Check("and nothing is applied live while the tool asks for a restart",
            appliedNotAdvertised.Count == 0,
            appliedNotAdvertised.Count == 0 ? null : string.Join(", ", appliedNotAdvertised));

        // Applying is a merge, not a swap: the fields that are not live must survive it. This is
        // what stops a site that edited storage.root and then nudged a threshold finding its
        // recorder writing somewhere else mid-run.
        var running = new PixelMotionOptions
        {
            AreaThreshold = 0.0025, Width = 160, Height = 90, Fps = 4,
            IgnoreRegions = [new MotionRegion(0.5, 0.5, 0.25, 0.25)]
        };
        var timings = new ClipTimings(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(10));
        var seg = new ContinuousTimings(TimeSpan.FromMinutes(5));
        var trig = new TriggerFilter(null, null);
        var live = new LiveSettings(running, timings, seg, trig);

        // A freshly computed record that differs in a live field AND in fields that must not move.
        var incoming = running with { AreaThreshold = 0.01, Width = 320, Height = 180, Fps = 12 };
        var applied = live.Apply(incoming, timings, seg, trig);

        Check("a live field is adopted", Math.Abs(live.Motion.AreaThreshold - 0.01) < 1e-9, applied.Count.ToString());
        Check("the analysis geometry is not, because a running decoder is using it",
            live.Motion is { Width: 160, Height: 90, Fps: 4 });
        Check("and the zone is left alone when only the threshold moved",
            live.Motion.IgnoreRegions.Count == 1);

        Check("applying the same settings twice reports no change the second time",
            live.Apply(incoming, timings, seg, trig).Count == 0 && live.Applied == 1);

        ClipTimingsLandOnTheNextClip(live, incoming, timings, seg, trig);

        // The differencer must pick a change up without losing what it carries between frames -
        // the reference frame and the warm-up count. Rebuilding it would reset both, and the
        // camera would be blind for a warm-up at the exact moment somebody is watching.
        var source = live;
        var differ = new FrameDifferencer(() => source.Motion);
        var grey = new byte[160 * 90];
        for (var i = 0; i < 12; i++) differ.Push(grey);
        var seenBefore = differ.Seen;

        source.Apply(running with { AreaThreshold = 0.2 }, source.Clip, source.Segment, source.Triggers);
        differ.Push(grey);

        Check("a threshold change does not reset the differencer's warm-up or reference frame",
            differ.Seen == seenBefore + 1, $"{seenBefore} -> {differ.Seen}");

        LiveRetentionAppliesTheClocksAndNothingElse();
        ASaveIsJudgedByWhatItMoved();
        EveryObjectDetectorKeyNeedsARestart();
    }

    /// <summary>
    /// The clip timings: what may change under a running recorder, what may not, and what the
    /// site is told about when it lands.
    /// </summary>
    private static void ClipTimingsLandOnTheNextClip(
        LiveSettings live, PixelMotionOptions motion, ClipTimings before, ContinuousTimings segment,
        TriggerFilter triggers)
    {
        // Both spellings, because a camera's effective value resolves camera override -> site
        // default -> built-in. One live and the other not would be right for part of a fleet and
        // silently wrong for the rest.
        foreach (var key in new[] { "postRoll", "mergeWindow", "maxClipMinutes" })
        {
            Check($"{key} is live on a camera - it is read when a clip opens", LiveTunable.IsLive(key));
            Check($"defaults.{key} is live too, or half this fleet would be told the wrong thing",
                LiveTunable.IsLive("defaults." + key));
        }

        // The trap this design missed first time round, and the one check here that guards a
        // failure nobody would see: PreRollBuffer is sized once and evicts anything older, so a
        // raised pre-roll would hand back a SHORTER clip than the setting says. Quietly, in the
        // reassuring direction.
        Check("the pre-roll is not live, on either spelling - the buffer would have to be resized",
            !LiveTunable.IsLive("preRoll") && !LiveTunable.IsLive("defaults.preRoll"));

        Check("and it is not one of the timings the holder can carry at all",
            typeof(ClipTimings).GetProperty("PreRoll") is null);

        // A change is adopted, and says which clip it will be true of. "In force now" would be a
        // lie on a camera in the middle of a ten-minute merge.
        var after = before with { PostRoll = TimeSpan.FromSeconds(30) };
        var said = live.Apply(motion, after, segment, triggers);

        Check("a clip timing is adopted", live.Clip.PostRoll == TimeSpan.FromSeconds(30));
        Check("and the change says it lands on the next clip, not on one already open",
            said.Any(w => w.Contains("postRoll") && w.Contains("next clip")),
            string.Join("; ", said));

        Check("the timings that did not move are left alone",
            live.Clip.MergeWindow == before.MergeWindow && live.Clip.MaxClipLength == before.MaxClipLength);

        Check("applying the same timings twice reports no change the second time",
            live.Apply(motion, after, segment, triggers).Count == 0);

        // The substream tier's own, and the same rule: a segment rotates on the length it began
        // with, or its length is neither the old setting nor the new one.
        Check("segmentMinutes is live on both spellings",
            LiveTunable.IsLive("segmentMinutes") && LiveTunable.IsLive("defaults.segmentMinutes"));

        var longer = segment with { SegmentLength = TimeSpan.FromMinutes(2) };
        var saidSeg = live.Apply(motion, after, longer, triggers);

        Check("a segment length is adopted", live.Segment.SegmentLength == TimeSpan.FromMinutes(2));
        Check("and says it lands on the next segment, not on one already being written",
            saidSeg.Any(w => w.Contains("segmentMinutes") && w.Contains("next segment")),
            string.Join("; ", saidSeg));

        Check("keeping the substream is not live - it decides whether the tier exists at all",
            LiveTunable.EffectOf("continuous") == SettingEffect.NeedsRestart
            && LiveTunable.EffectOf("defaults.continuous") == SettingEffect.NeedsRestart);

        TriggerFilterIsMatchedAgainstTheNextEvent(live, motion, after, longer);
    }

    /// <summary>
    /// The one live pair that is not latched, because a notification is over the instant it is
    /// judged - and the only one read off the event task rather than the frame loop.
    /// </summary>
    private static void TriggerFilterIsMatchedAgainstTheNextEvent(
        LiveSettings live, PixelMotionOptions motion, ClipTimings clip, ContinuousTimings segment)
    {
        Check("objectClasses and triggerTopics are live - they are matched per event",
            LiveTunable.IsLive("objectClasses") && LiveTunable.IsLive("triggerTopics"));

        // No site-wide spelling, unlike every other live pair. A topic set is what a camera says
        // about itself, so an inherited default would be a claim about a camera nobody has asked.
        Check("and neither has a site-wide spelling to keep in step",
            !LiveTunable.Keys.ContainsKey("defaults.objectClasses")
            && !LiveTunable.Keys.ContainsKey("defaults.triggerTopics"));

        // Neither says when it lands, because "at once" is the answer and a phrase would only be
        // there to be read as a delay.
        Check("neither is qualified with a wait, because there is not one",
            LiveTunable.LandsWhen("objectClasses") is null && LiveTunable.LandsWhen("triggerTopics") is null);

        var topics = new TriggerFilter(null, ["VideoSource/MotionAlarm"]);
        var said = live.Apply(motion, clip, segment, topics);

        Check("a topic override is adopted",
            live.Triggers.TriggerTopics is ["VideoSource/MotionAlarm"]);
        Check("and says it is matched against the next event",
            said.Any(w => w.Contains("triggerTopics") && w.Contains("next event")),
            string.Join("; ", said));

        // The trap in comparing a record with an array member: the compiler's == is reference
        // equality there, so two freshly parsed configs would differ on every single reload and
        // every reload would report a change nobody made.
        var reparsed = new TriggerFilter(null, ["VideoSource/MotionAlarm"]);

        Check("the same topics parsed again are not reported as a change",
            live.Apply(motion, clip, segment, reparsed).Count == 0);

        var classes = reparsed with { ObjectClasses = ["Human"] };
        var saidClasses = live.Apply(motion, clip, segment, classes);

        Check("a class list is adopted alongside the topics it arrived with",
            live.Triggers.ObjectClasses is ["Human"]
            && live.Triggers.TriggerTopics is ["VideoSource/MotionAlarm"],
            string.Join("; ", saidClasses));

        // Clearing a topic override is not "nothing triggers" - it hands the decision back to the
        // built-in classification, and the line has to read that way or somebody will believe the
        // camera has been switched off.
        var cleared = live.Apply(motion, clip, segment, new TriggerFilter(["Human"], null));

        Check("clearing a topic override says the built-in classification decides again",
            cleared.Any(w => w.Contains("triggerTopics") && w.Contains("built-in")),
            string.Join("; ", cleared));

        // The one place the three are named together, so ClipOptions and the holder cannot come
        // to disagree about which number is which.
        var options = new ClipOptions
        {
            PostRoll = TimeSpan.FromSeconds(7),
            MergeWindow = TimeSpan.FromSeconds(11),
            MaxClipLength = TimeSpan.FromMinutes(3)
        };

        Check("ClipOptions hands out its own three timings and not somebody else's",
            options.Timings == new ClipTimings(TimeSpan.FromSeconds(7), TimeSpan.FromSeconds(11), TimeSpan.FromMinutes(3)));

        // A fourth copy of the built-in numbers, and the fourth is the one 'watch' prints. The
        // seed and the fallback already have to agree; this is the same rule one record further
        // out, and re-introducing the drift on purpose makes it fail.
        var built = new ClipOptions();

        Check("what ClipOptions falls back to is what RecordingDefaults says",
            built.PreRoll == TimeSpan.FromSeconds(RecordingDefaults.PreRollSeconds)
            && built.PostRoll == TimeSpan.FromSeconds(RecordingDefaults.PostRollSeconds)
            && built.MergeWindow == TimeSpan.FromSeconds(RecordingDefaults.MergeWindowSeconds)
            && built.MaxClipLength == TimeSpan.FromMinutes(RecordingDefaults.MaxClipMinutes),
            $"pre {built.PreRoll.TotalSeconds:0} post {built.PostRoll.TotalSeconds:0} " +
            $"merge {built.MergeWindow.TotalSeconds:0} max {built.MaxClipLength.TotalMinutes:0}");

        TheObjectTierIsLiveOnlyWhereItCanBe(motion, clip, segment);
    }

    /// <summary>
    /// The conditional key, from the holder's side. The refusal is the half worth pinning: a
    /// surface reads a heartbeat up to ten seconds old and can be wrong about a camera, so the
    /// holder has to be the thing that cannot be.
    /// </summary>
    private static void TheObjectTierIsLiveOnlyWhereItCanBe(
        PixelMotionOptions motion, ClipTimings clip, ContinuousTimings segment)
    {
        var triggers = new TriggerFilter(null, null);

        var able = new LiveSettings(motion, clip, segment, triggers, AiTier.Off, canClassify: true);

        var observing = able.Apply(motion, clip, segment, triggers, new AiTier(OpenTrueViewConfig.AiMode.Observe));

        Check("a camera that can classify adopts a tier it was off for",
            able.Ai is { Mode: "observe", Running: true, Gate: false } && able.Declined.Count == 0,
            string.Join("; ", observing));
        Check("and says the detector is starting rather than that it is already gating",
            observing.Any(w => w.Contains("aiMode") && w.Contains("starting")),
            string.Join("; ", observing));

        var gating = able.Apply(motion, clip, segment, triggers, new AiTier(OpenTrueViewConfig.AiMode.Gate));

        Check("observe to gate is a flip, not a start", able.Ai.Gate
            && gating.Any(w => w.Contains("next trigger")), string.Join("; ", gating));

        // The transition that matters most, and the reason this key was worth doing at all: the
        // gate is the one setting that can stop a clip being recorded, and needing a restart to
        // back one out is the wrong way round.
        var back = able.Apply(motion, clip, segment, triggers, new AiTier(OpenTrueViewConfig.AiMode.Observe));

        Check("and gate back to observe is a flip too, so a gate can be backed out at once",
            !able.Ai.Gate && able.Ai.Running, string.Join("; ", back));

        var offAgain = able.Apply(motion, clip, segment, triggers, AiTier.Off);

        Check("switching the tier off says every trigger will now be recorded",
            !able.Ai.Running && offAgain.Any(w => w.Contains("every trigger")),
            string.Join("; ", offAgain));

        // The refusal. A camera whose substream nothing is pulling has no frames to give, so
        // starting a detector on it is a restart however the setting is spelled - and the holder
        // says so rather than adopting a mode that would silently never take effect.
        var unable = new LiveSettings(motion, clip, segment, triggers, AiTier.Off, canClassify: false);

        var refused = unable.Apply(motion, clip, segment, triggers, new AiTier(OpenTrueViewConfig.AiMode.Gate));

        Check("a camera that cannot classify does not adopt a tier it could never run",
            !unable.Ai.Running && refused.Count == 0);
        Check("and says so, because a refusal nobody prints is a setting silently never in force",
            unable.Declined.Count == 1 && unable.Declined[0].Contains("aiMode")
            && unable.Declined[0].Contains("restart"),
            string.Join("; ", unable.Declined));

        // A caller with no object tier at all - `watch`, and most of this file - must not have
        // one implied for it. "This caller does not deal in the tier" and "the site switched it
        // off" are different facts, and only one of them should stop a detector.
        var untouched = new LiveSettings(motion, clip, segment, triggers,
                                         new AiTier(OpenTrueViewConfig.AiMode.Observe), canClassify: true);

        untouched.Apply(motion with { AreaThreshold = 0.05 }, clip, segment, triggers);

        Check("a caller that says nothing about the tier leaves it exactly as it was",
            untouched.Ai.Mode == OpenTrueViewConfig.AiMode.Observe);
    }

    /// <summary>
    /// The site-wide half. The sharp one is the root: it arrives in the same record as the three
    /// clocks and must never be adopted, or the sweep would expire one tree while the recorders
    /// wrote into another - and nothing would look wrong until somebody went looking for last
    /// month.
    /// </summary>
    /// <summary>
    /// What a save is told about the running recorder, which is now decided per key rather than
    /// by which form was posted. Both halves are pinned: the diff that says what moved, and the
    /// judgement that says what to do about it.
    /// </summary>
    private static void ASaveIsJudgedByWhatItMoved()
    {
        var beat = new Heartbeat { Pid = 4242, At = DateTimeOffset.UtcNow, LiveTunables = true };
        var old = beat with { LiveTunables = false };
        var stale = beat with { At = DateTimeOffset.UtcNow.AddMinutes(-5) };
        var now = DateTimeOffset.UtcNow;

        // A delay written against a key that needs a restart is a sentence nobody will ever see,
        // so it would sit there being wrong for ever.
        var strayDelay = LiveTunable.Delayed.Where(k => !LiveTunable.IsLive(k)).ToList();
        Check("every setting with a stated delay is one that is actually live",
            strayDelay.Count == 0, strayDelay.Count == 0 ? null : string.Join(", ", strayDelay));

        var live = LiveNotice.For(["motionIgnore"], beat, now);
        Check("a live key on a recorder that can adopt it is picked up, not restarted for",
            live is { ShouldReload: true, OlderRecorder: false } && live.NeedRestart.Count == 0);

        // The dangerous direction: saying it had been picked up on the strength of the build doing
        // the telling rather than the build doing the recording.
        var older = LiveNotice.For(["motionIgnore"], old, now);
        Check("the same key on an older recorder needs a restart, and says why",
            older is { ShouldReload: false, OlderRecorder: true }
            && older.NeedRestart.SequenceEqual(["motionIgnore"]));

        // A threshold is compared against the next frame, so there is nothing to qualify - which
        // is what lets a surface say "in force now" and mean it.
        Check("a change that lands at once carries no delay to explain", live.Lands.Count == 0);

        // The two that do not, and the reason this exists: both were being reported as in force
        // now, which is true of neither.
        Check("a retention clock says it waits for the next sweep",
            LiveNotice.For(["storage.retentionDays"], beat, now).Lands is [var sweep]
            && sweep.Contains("sweep"));

        Check("a clip timing says it waits for the next clip",
            LiveNotice.For(["postRoll"], beat, now).Lands is [var clip] && clip.Contains("next clip"));

        // Three keys of one save that share a delay say it once, not three times.
        Check("keys that land at the same moment say so once",
            LiveNotice.For(["postRoll", "mergeWindow", "maxClipMinutes"], beat, now).Lands.Count == 1);

        // An older recorder was told nothing, so there is nothing waiting to happen either -
        // saying when a change lands would be the same confident lie in a smaller font.
        Check("an older recorder is promised no delayed change either",
            LiveNotice.For(["postRoll"], old, now).Lands.Count == 0);

        var mixed = LiveNotice.For(["motionThreshold", "recordAudio"], beat, now);
        Check("a save that moved both gets both answers, not the safer one",
            mixed.PickedUp.SequenceEqual(["motionThreshold"])
            && mixed.NeedRestart.SequenceEqual(["recordAudio"])
            && mixed.ShouldReload);

        Check("a key nobody has classified is answered with a restart",
            LiveNotice.For([SettingChanges.Unclassified], beat, now).NeedRestart.Count == 1);

        // The branch that stops a rename advising somebody to restart their NVR.
        Check("renaming a camera is said nothing about at all",
            LiveNotice.For(["name"], beat, now).Silent);

        // Unsure counts as not running, in both of the ways it can be unsure.
        Check("no recorder means silence", LiveNotice.For(["recordAudio"], null, now).Silent);
        Check("and so does a heartbeat that has gone stale",
            LiveNotice.For(["recordAudio"], stale, now).Silent);

        // ---- the key whose answer is the camera's ------------------------------------------
        //
        // The whole point of threading a camera through. Four cameras on one heartbeat: one the
        // tier could start on, one it could not, one the recorder has no plan for, and one from a
        // recorder that does not report the field at all. Only the first may answer "live".
        var fleet = beat with
        {
            Cameras =
            [
                new HeartbeatCamera("cam-25", true, true, false, true, CanClassify: true),
                new HeartbeatCamera("cam-27", true, false, false, true, CanClassify: false),
                new HeartbeatCamera("cam-29", true, true, false, true)
            ]
        };

        var onACamera = LiveNotice.For(["aiMode"], fleet, now, "cam-25");
        Check("aiMode is picked up on a camera whose substream a detector could read",
            onACamera is { ShouldReload: true } && onACamera.NeedRestart.Count == 0
            && onACamera.RestartWhy.Count == 0);

        var noSubstream = LiveNotice.For(["aiMode"], fleet, now, "cam-27");
        Check("and needs a restart on one whose substream nothing is pulling",
            noSubstream is { ShouldReload: false } && noSubstream.NeedRestart is ["aiMode"]);
        Check("and says why, because the same edit is instant on the camera beside it",
            noSubstream.RestartWhy.Count == 1
            && noSubstream.RestartWhy[0].Contains("substream"),
            string.Join("; ", noSubstream.RestartWhy));

        // Three ways of not knowing, and all three must round to the restart. Answering "live"
        // for any of them is the failure the conditional answer exists to prevent: a site told no
        // restart was needed, and a tier that silently never started.
        Check("a recorder too old to report the field means a restart, not a guess",
            LiveNotice.For(["aiMode"], fleet, now, "cam-29").NeedRestart is ["aiMode"]);
        Check("so does a camera this recorder has no plan for",
            LiveNotice.For(["aiMode"], fleet, now, "cam-99").NeedRestart is ["aiMode"]);
        Check("and so does not naming a camera at all",
            LiveNotice.For(["aiMode"], fleet, now).NeedRestart is ["aiMode"]);

        // The reason belongs to the conditional key alone. A key that needs a restart everywhere
        // must not acquire a "because", or it invites somebody to go looking for a camera to fix.
        Check("a key that needs a restart everywhere is given no camera-shaped excuse",
            LiveNotice.For(["recordAudio"], fleet, now, "cam-27").RestartWhy.Count == 0);

        // A camera the tier can run on is still not a camera that can adopt anything, if the
        // build recording it predates the whole feature.
        Check("and an older build is still an older build, whatever the camera can do",
            LiveNotice.For(["aiMode"], old with { Cameras = fleet.Cameras }, now, "cam-25")
                is { OlderRecorder: true, ShouldReload: false });

        // ---- what moved -------------------------------------------------------------------

        var camera = new CameraConfig
        {
            Id = "cam-22", Name = "Loading dock", Host = "192.168.20.22",
            Username = "admin", Password = Secret.Plain("")
        };

        Check("a save that changed nothing is a save nothing is said about",
            SettingChanges.Between(camera, camera).Count == 0);

        Check("and one that moved one field names that field and no other",
            SettingChanges.Between(camera, camera with { Name = "FRONT ENTRY" })
                .SequenceEqual(["name"]));

        // The catch-all. A profile is not a config-set key, so nothing above names it - and a
        // camera that has been re-probed onto a different stream is exactly the case where
        // saying nothing would be worst.
        Check("a field no key covers is still reported, under a name that means 'restart'",
            SettingChanges.Between(camera, camera with { Record = new ProfileRef { Uri = "rtsp://x/1" } })
                .SequenceEqual([SettingChanges.Unclassified]));

        // Every key the table describes has to be reachable from a diff, or a page would save it
        // and say nothing. This is the check that fails when a key is added to the table and not
        // to SettingChanges - the silent hole, and the only one of these faults that never shows.
        var everything = new List<string>();

        everything.AddRange(SettingChanges.Between(camera, camera with
        {
            Name = "other", Host = "192.168.20.23", Username = "root", Enabled = false,
            ClockManual = true, ClockReadOnly = true,
            ObjectClasses = ["Human"], TriggerTopics = ["Motion"],
            Tuning = new RecordingOverrides
            {
                PreRollSeconds = 1, PostRollSeconds = 2, MergeWindowSeconds = 3,
                MaxClipMinutes = 4, SegmentMinutes = 5, Continuous = true, RecordAudio = true,
                ListenAudio = true, TalkAudio = true, PtzControl = true, PtzPower = 3,
                MotionMode = "pixel", MotionThreshold = 0.5,
                MotionIgnore = [new MotionRegion(0, 0, 0.1, 0.1)], AiMode = "observe"
            }
        }));

        everything.AddRange(SettingChanges.Between(
            RecordingDefaults.Block,
            RecordingDefaults.Block with
            {
                PreRollSeconds = 99, PostRollSeconds = 98, MergeWindowSeconds = 97,
                MaxClipMinutes = 96, SegmentMinutes = 95, Continuous = true
            },
            "defaults."));

        everything.AddRange(SettingChanges.Between(
            new StorageOptions(),
            new StorageOptions
            {
                Root = @"W:\elsewhere", RetentionDays = 9, ContinuousRetentionDays = 8, MinFreeGb = 7
            }));

        var unreachable = LiveTunable.Keys.Keys
            .Where(k => !everything.Contains(k, StringComparer.OrdinalIgnoreCase))
            .ToList();

        Check("every key the table describes is one a save can report having moved",
            unreachable.Count == 0,
            unreachable.Count == 0 ? null : string.Join(", ", unreachable));

        // And the mirror of it, which the check above cannot ask. That one moves every field at
        // once and looks for keys that are missing; this one moves ONE field and looks for keys
        // that should not be there.
        //
        // The difference is not academic. A field compared explicitly and then left out of the
        // catch-all's normalisation is reported twice - under its own name, and again as
        // "(something else)", which resolves to needing a restart. That is a warning to restart a
        // recorder over a setting it does not read, which is the crying-wolf direction the whole
        // table exists to avoid. It had happened to listenAudio and talkAudio, and every check
        // above passed throughout, because a key that is reported is reachable.
        var bare = new CameraConfig { Id = "cam-x", Host = "192.168.20.9" };

        foreach (var (key, moved) in new (string, RecordingOverrides)[]
        {
            ("preRoll",         new RecordingOverrides { PreRollSeconds = 7 }),
            ("postRoll",        new RecordingOverrides { PostRollSeconds = 7 }),
            ("mergeWindow",     new RecordingOverrides { MergeWindowSeconds = 7 }),
            ("maxClipMinutes",  new RecordingOverrides { MaxClipMinutes = 7 }),
            ("segmentMinutes",  new RecordingOverrides { SegmentMinutes = 7 }),
            ("continuous",      new RecordingOverrides { Continuous = true }),
            ("recordAudio",     new RecordingOverrides { RecordAudio = true }),
            ("listenAudio",     new RecordingOverrides { ListenAudio = true }),
            ("talkAudio",       new RecordingOverrides { TalkAudio = true }),
            ("motionMode",      new RecordingOverrides { MotionMode = "pixel" }),
            ("motionThreshold", new RecordingOverrides { MotionThreshold = 0.5 }),
            ("aiMode",          new RecordingOverrides { AiMode = "observe" })
        })
        {
            var reported = SettingChanges.Between(bare, bare with { Tuning = moved });

            Check($"moving only {key} reports exactly that key",
                reported.Count == 1 && reported[0] == key,
                string.Join(", ", reported));
        }
    }

    private static void LiveRetentionAppliesTheClocksAndNothingElse()
    {
        Check("the clip retention clock is live",
            LiveTunable.IsLive("storage.retentionDays"));
        Check("the substream retention clock is live",
            LiveTunable.IsLive("storage.continuousRetentionDays"));
        Check("the free-space floor is live",
            LiveTunable.IsLive("storage.minFreeGb"));

        var running = new StorageOptions
        {
            Root = @"V:\OpenTrueView", RetentionDays = 30, ContinuousRetentionDays = 14, MinFreeGb = 20
        };
        var live = new LiveRetention(running);

        // A file that has had its clocks lowered AND its root moved - which is exactly what a site
        // sizing itself down would do in one edit.
        var changed = live.Apply(new StorageOptions
        {
            Root = @"W:\OpenTrueView", RetentionDays = 11, ContinuousRetentionDays = 1, MinFreeGb = 40
        });

        Check("the three clocks are adopted",
            live.Storage is { RetentionDays: 11, ContinuousRetentionDays: 1, MinFreeGb: 40 },
            string.Join("; ", changed));

        Check("the footage root is NOT, whatever the file now says",
            live.Storage.Root == @"V:\OpenTrueView", live.Storage.Root);

        // Lowering a clock does not take effect from now on: the next sweep deletes what is
        // already past it. Somebody reading three numbers move should be told that in words.
        Check("lowering a clock says what the next sweep will delete",
            changed.Any(c => c.Contains("deletes clips footage between 11 and 30 days old")),
            string.Join("; ", changed));

        Check("raising one does not, because nothing is deleted by it",
            !live.Apply(running with { Root = @"V:\OpenTrueView", RetentionDays = 60 })
                  .Any(c => c.Contains("deletes")));

        Check("applying the same policy twice reports no change the second time",
            live.Apply(live.Storage).Count == 0 && live.Applied == 2);

        // The sweep runs on a half-hour timer, so "it is in force" is not by itself evidence that
        // anything will happen. A holder that has never swept says nothing rather than guessing.
        var now = DateTimeOffset.Parse("2026-08-22T14:00:00Z");
        Check("a policy change cannot say when the sweep is due before one has run",
            live.NextSweepIn(TimeSpan.FromMinutes(30), now) is null);

        live.LastSweep = now.AddMinutes(-10);
        Check("and says how long until it is acted on once one has",
            live.NextSweepIn(TimeSpan.FromMinutes(30), now) == "in about 20 minute(s)");
    }

    private static void ConfigSurvivesARoundTrip()
    {
        var path = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}.json");

        try
        {
            var original = new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = @"D:\clips", RetentionDays = 45, MinFreeGb = 25 },
                Cameras =
                {
                    new CameraConfig
                    {
                        Id = "cam-22", Name = "Loading dock", Host = "192.168.20.22",
                        Username = "admin", Password = Secret.Plain(""),
                        Record = new ProfileRef { Uri = "rtsp://x/1", Codec = "H265", Width = 3840, Height = 2160, Fps = 6, GovLength = 16 },
                        Tuning = new RecordingOverrides { PreRollSeconds = 15 },
                        ObjectClasses = ["Human"]
                    }
                }
            };

            original.Save(path);
            var loaded = OpenTrueViewConfig.Load(path);

            var cam = loaded.Find("cam-22");

            Check("config round-trips through JSON",
                cam is { Name: "Loading dock", Username: "admin" }
                && cam.Record?.Width == 3840
                && cam.Tuning?.PreRollSeconds == 15
                && cam.ObjectClasses is ["Human"]
                && loaded.Storage.RetentionDays == 45);

            // An empty password is a real value on this fleet - the four Reolinks use one -
            // and must not come back as null or as "unset".
            Check("an empty password survives as empty, not missing", cam!.Password.Reveal() == "");

            Check("a camera is findable by id, host and name",
                loaded.Find("192.168.20.22") is not null && loaded.Find("Loading dock") is not null);
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }

    private static void OverridesBeatDefaultsAndDefaultsBeatNothing()
    {
        var config = new OpenTrueViewConfig
        {
            Defaults = new RecordingOverrides { PreRollSeconds = 8, PostRollSeconds = 12 }
        };

        var cam = new CameraConfig { Id = "x", Tuning = new RecordingOverrides { PreRollSeconds = 20 } };
        var options = config.ClipOptionsFor(cam, ".");

        Check("a camera override wins", options.PreRoll == TimeSpan.FromSeconds(20));
        Check("the site default applies where there is no override", options.PostRoll == TimeSpan.FromSeconds(12));
        Check("the built-in fallback applies where there is neither", options.MergeWindow == TimeSpan.FromSeconds(20));

        // The check that would have caught it, and the reason this one exists at all.
        //
        // The built-in settings were written down twice - once as what a new config is seeded
        // with, once as the fallback for a field nobody set - and they had drifted apart on
        // post-roll: 30 against 10, on the single largest lever this site has over its storage.
        // Neither copy was wrong where it was read, which is why nothing caught it for months and
        // why reading the code would not have either. It surfaced only when the site asked for a
        // "back to defaults" button, because that is a question with one answer.
        //
        // So the two are asked the same question at once. A default that exists in two places
        // will eventually disagree with itself; the cheap defence is a check that reads both.
        var fresh = new OpenTrueViewConfig();
        var untouched = fresh.ClipOptionsFor(new CameraConfig { Id = "y" }, ".");

        Check("what a new config is seeded with is what an unset field falls back to",
            untouched.PreRoll == TimeSpan.FromSeconds(RecordingDefaults.PreRollSeconds) &&
            untouched.PostRoll == TimeSpan.FromSeconds(RecordingDefaults.PostRollSeconds) &&
            untouched.MergeWindow == TimeSpan.FromSeconds(RecordingDefaults.MergeWindowSeconds) &&
            untouched.MaxClipLength == TimeSpan.FromMinutes(RecordingDefaults.MaxClipMinutes),
            $"seeded pre {fresh.Defaults.PreRollSeconds} post {fresh.Defaults.PostRollSeconds}, " +
            $"resolved pre {untouched.PreRoll.TotalSeconds:0} post {untouched.PostRoll.TotalSeconds:0}");

        Check("and the same holds for the substream tier and the trigger source",
            fresh.ContinuousOptionsFor(new CameraConfig { Id = "y" }, ".").SegmentLength
                == TimeSpan.FromMinutes(RecordingDefaults.SegmentMinutes) &&
            fresh.ContinuousEnabledFor(new CameraConfig { Id = "y" }) == RecordingDefaults.Continuous &&
            fresh.MotionModeFor(new CameraConfig { Id = "y" }) == RecordingDefaults.MotionMode);

        // "Back to site defaults" on a camera card empties its overrides rather than typing the
        // site's numbers into them, and those are different futures: an emptied field follows a
        // later change to the site default and a typed one never does again. Pinned because the
        // page's button would look identical either way on the day it was pressed.
        var site = new OpenTrueViewConfig { Defaults = new RecordingOverrides { PreRollSeconds = 7 } };
        var cleared = new CameraConfig { Id = "z", Tuning = new RecordingOverrides() };

        Check("a camera with its overrides emptied follows the site, not the value it used to hold",
            site.ClipOptionsFor(cleared, ".").PreRoll == TimeSpan.FromSeconds(7));

        Check("and emptying them is what IsEmpty means, so nothing is left pinned",
            cleared.Tuning!.IsEmpty);
    }

    /// <summary>
    /// Runs something that reports through a <c>warn</c> callback and says whether it said
    /// anything - optionally, anything containing <paramref name="containing"/>. The remedy in a
    /// refusal is the useful half of it, so it is worth pinning that the refusal carries one.
    /// </summary>
    private static bool Warned(Action<Action<string>> act, string containing)
    {
        var said = new List<string>();
        act(said.Add);
        return said.Any(w => w.Contains(containing, StringComparison.OrdinalIgnoreCase));
    }

    private static void SecretsRoundTrip()
    {
        const string password = "n0t-the-real-one!";

        // A literal, deliberately, and the only check in here that asserts on a constant rather
        // than on behaviour.
        //
        // DPAPI's optional entropy is mixed into the key, so every camera password ever stored by
        // any installed site was sealed with this exact string. The round-trip below cannot notice
        // it changing - it encrypts and decrypts with whatever the current value is, so it passes
        // just as happily with the wrong one - and that is exactly what happened when the sweep
        // renaming CamWatch to Open True View rewrote it. Every stored credential on the live site
        // would have become permanently unreadable, and the recorder's way of saying so is to skip
        // all fourteen cameras and exit into a scheduled task's standard error.
        //
        // So this is a tripwire against a class of edit rather than a test of logic: it fails the
        // moment somebody renames their way through this file, and the comment on the constant
        // says what to do instead.
        Check("the DPAPI entropy is unchanged, because it is key material and not a name",
            Secret.DpapiEntropy == "CamWatch/camera-credential/v1", Secret.DpapiEntropy);

        // Off Windows this seals under a key file; pointed at a scratch one for the whole check,
        // so the self-test never makes the real key (see SealedBox.KeyPathForTests).
        var keyScratch = Path.Combine(Path.GetTempPath(), $"otv-selftest-key-{Guid.NewGuid():N}");
        SealedBox.KeyPathForTests = Path.Combine(keyScratch, "secret.key");
        try
        {
        var protectedSecret = Secret.Protect(password);

        if (OperatingSystem.IsWindows())
        {
            Check("a password survives protect/reveal", protectedSecret?.Reveal() == password,
                protectedSecret?.Enc);

            Check("the plaintext is not sitting in the stored value",
                protectedSecret is not null
                && (!protectedSecret.Value.Contains(password, StringComparison.Ordinal)
                    || protectedSecret.Enc == "plain"));

            Check("Describe never leaks the password",
                protectedSecret is not null
                && !protectedSecret.Describe().Contains(password, StringComparison.Ordinal));
        }
        else
        {
            // Until 2026-12-20 this was a refusal: no DPAPI meant no way to store a password
            // except by hand. Now it is sealed under the key file beside the config, which is
            // what lets the browser's add-camera form work on a Linux install at all.
            Check("without DPAPI a password is sealed under this machine's key, not refused",
                protectedSecret is { Enc: "sealed" } && protectedSecret.Reveal() == password,
                protectedSecret?.Enc);
        }
        }
        finally
        {
            SealedBox.KeyPathForTests = null;
            try { Directory.Delete(keyScratch, recursive: true); } catch { }
        }

        // The sealed form is checked on every platform against a scratch key, because the host
        // that runs this self-test most is Windows and would otherwise never exercise it.
        {
            var scratch = Path.Combine(Path.GetTempPath(), $"otv-selftest-{Guid.NewGuid():N}");
            var keyPath = Path.Combine(scratch, "secret.key");
            try
            {
                var sealedSecret = Secret.Sealed(password, keyPath);

                Check("a sealed password survives seal/open with its key",
                    sealedSecret.RevealSealed(keyPath) == password);
                Check("the sealed value does not contain the password",
                    !sealedSecret.Value.Contains(password, StringComparison.Ordinal)
                    && !Encoding.UTF8.GetString(Convert.FromBase64String(sealedSecret.Value)).Contains(password));
                Check("sealing twice gives two different values (a fresh nonce each time)",
                    Secret.Sealed(password, keyPath).Value != sealedSecret.Value);
                Check("the key file is made once and reused", File.ReadAllBytes(keyPath).Length == 32
                    && Secret.Sealed(password, keyPath).RevealSealed(keyPath) == password);
                Check("Describe says encrypted and never leaks the password",
                    sealedSecret.Describe() == "(encrypted, this machine)");

                if (!OperatingSystem.IsWindows())
                    Check("the key file is readable by its owner only",
                        (File.GetUnixFileMode(keyPath) & (UnixFileMode.GroupRead | UnixFileMode.OtherRead)) == 0);

                // Another machine's key - a config copied between hosts - must fail closed, and
                // say what to do, rather than return garbage.
                var otherKey = Path.Combine(scratch, "other.key");
                SealedBox.LoadOrCreateKey(otherKey);
                Check("a password sealed under another key does not open",
                    sealedSecret.RevealSealed(otherKey) is null);
                Check("and says to re-enter it",
                    Warned(w => sealedSecret.RevealSealed(otherKey, w), "config passwd"));

                Check("a missing key reveals nothing and says where it looked",
                    Warned(w => sealedSecret.RevealSealed(Path.Combine(scratch, "absent.key"), w), "absent.key"));

                var tampered = Convert.FromBase64String(sealedSecret.Value);
                tampered[^1] ^= 1;
                Check("a tampered sealed value is refused",
                    (sealedSecret with { Value = Convert.ToBase64String(tampered) }).RevealSealed(keyPath) is null);

                // Key material, like the DPAPI entropy: pinned as a literal for the same reason.
                Check("the sealed-box purpose is unchanged, because it is key material",
                    SealedBox.Purpose == "OpenTrueView/camera-credential/sealed/v1");
            }
            finally
            {
                try { Directory.Delete(scratch, recursive: true); } catch { }
            }
        }

        // An empty password is a real value on this fleet - the four Reolinks have none - and
        // there is nothing in it to protect, so it is never refused on any platform. Refusing it
        // would be four cameras that cannot be configured at all.
        var empty = Secret.Protect("");
        Check("an empty password is stored rather than refused, on every platform",
            empty is { Enc: "plain", Value: "" });

        Check("and it is not warned about either", !Warned(w => Secret.Protect("", warn: w), ""));

        // The same is true when machine scope is asked for, which is what 'config passwd
        // --rescope machine' does to every camera at once. On this fleet four of the fourteen
        // have an empty password and had been holding a DPAPI blob wrapping nothing, so the
        // re-scope correctly turned them into plain rather than into a second empty blob. Pinned
        // because "10 machine, 4 plain" looks like a partial failure until you know why.
        Check("an empty password stays plain even when a scope is asked for",
            Secret.Protect("", machineScope: true) is { Enc: "plain", Value: "" });

        Environment.SetEnvironmentVariable("OPENTRUEVIEW_SELFTEST_SECRET", password);
        Check("an environment reference resolves",
            Secret.FromEnv("OPENTRUEVIEW_SELFTEST_SECRET").Reveal() == password);

        Check("a missing environment variable reveals nothing rather than empty",
            Secret.FromEnv("OPENTRUEVIEW_SELFTEST_ABSENT").Reveal() is null);
    }

    /// <summary>
    /// Recording audio: reading it off the wire and putting it in the file.
    ///
    /// <para>Fixtures rather than cameras, because the failures worth pinning are the ones a
    /// camera cannot conveniently produce - a packet carrying several access units, a config
    /// that declares a rate the payload type contradicts, and a file with two tracks in it.</para>
    /// </summary>
    private static void AudioIsReadAndWrittenCorrectly()
    {
        // The rate comes from the rtpmap, never the payload type. This is cam-23's own SDP
        // shape: RFC 3551 fixes payload type 0 as PCMU at 8000 Hz and the camera says 16000
        // beside it. Read the standard instead of the camera and that camera records at half
        // speed with every other number still looking right.
        var odd = Sdp.Parse(string.Join("\r\n",
            "m=audio 0 RTP/AVP 0",
            "a=rtpmap:0 PCMU/16000",
            "a=control:trackID=2")).Single();

        Check("an audio rtpmap beats the payload type's standard rate",
            odd is { IsAudio: true, Codec: "PCMU", ClockRate: 16000 },
            odd.Codec + "/" + odd.ClockRate);

        var stereo = Sdp.Parse(string.Join("\r\n",
            "m=audio 0 RTP/AVP 8",
            "a=rtpmap:8 PCMA/8000/2")).Single();

        Check("and the channel count is read when the camera gives one", stereo.Channels == 2);

        // ---- a backchannel offers a menu, not a format ---------------------------------
        //
        // cam-24's own shape, cut down: thirty-one payload types on the m= line, the last five
        // of them "a=rtpmap:122 /0" padding with no encoding name and no rate. A reader that
        // keeps the last rtpmap it sees lands on the padding and reports the camera as offering
        // nothing at 0 Hz - which is what this did, and which reads exactly like a camera with a
        // broken backchannel rather than like a parser that stopped one line too late.
        var menu = Sdp.Parse(string.Join("\r\n",
            "m=audio 0 RTP/AVP 97 8 0 122",
            "a=control:trackID=5",
            "a=rtpmap:97 L16/8000",
            "a=rtpmap:8 PCMA/8000",
            "a=rtpmap:0 PCMU/8000",
            "a=rtpmap:122 /0",
            "a=sendonly")).Single();

        Check("a backchannel's whole menu is kept, and its padding entries are not",
            menu.Formats.Count == 3 && menu.Formats.All(f => f.IsUsable),
            string.Join(", ", menu.Formats.Select(f => f.Summary)));

        Check("the menu keeps the m= line's order, which is the camera's preference",
            menu.Formats[0].Summary == "L16/8000" && menu.Formats[2].Summary == "PCMU/8000");

        Check("and the section's headline format is the first usable one, not the last seen",
            menu is { Codec: "L16", ClockRate: 8000, PayloadType: 97 },
            menu.Codec + "/" + menu.ClockRate);

        Check("a backchannel is marked with the direction the camera gave it",
            menu.Direction == "sendonly", menu.Direction ?? "(none)");

        // A payload type the camera declares and then says nothing else about. Legal, and cam-24
        // relies on it - so the RFC 3551 table is the only thing that knows what PT 8 is. This
        // does not contradict the check above it: there is no rtpmap here to be beaten by.
        var silent = Sdp.Parse(string.Join("\r\n",
            "m=audio 0 RTP/AVP 8 0",
            "a=sendonly")).Single();

        Check("a payload type with no rtpmap falls back to the RFC 3551 table",
            silent is { Codec: "PCMA", ClockRate: 8000 } && silent.Formats.Count == 2,
            silent.Codec + "/" + silent.ClockRate);

        // The whole point of asking two questions: a camera can offer one half and not the other,
        // and reporting the conjunction as either half alone is how a feature gets built against
        // hardware that cannot run it.
        Check("a backchannel with no speaker behind it is not talkback",
            !new CameraAudioReport("cam-x", "x", "10.0.0.1")
            {
                Backchannel = true,
                OutputsUnknown = "the camera refused the question"
            }.CanTalk);

        Check("and neither is a speaker with no backchannel",
            !new CameraAudioReport("cam-x", "x", "10.0.0.1")
            {
                Outputs = [new AudioOutput("AudioOutputToken", 50)]
            }.CanTalk);

        // ---- talking back: G.711 the other way round ----------------------------------
        //
        // Spot values confirmed against FFmpeg's own encoder rather than asserted from the
        // standard by eye - the same move as settling the QR encoder with jsQR. Ours agrees with
        // it on ten of these eleven; -1 differs by one code, which is the known symmetric-versus-
        // asymmetric rounding split at the bottom of the scale and is inaudible.
        Check("silence encodes to the G.711 idle codes",
            G711.ToMuLaw(0) == 0xFF && G711.ToALaw(0) == 0xD5);

        Check("and full scale encodes to the rails",
            G711.ToMuLaw(32767) == 0x80 && G711.ToALaw(32767) == 0xAA);

        // THE ONE THAT MATTERS. -(-32768) does not fit in a short, so an encoder written in short
        // leaves the magnitude negative and reads every field out of a still-signed number. The
        // sample comes back as full scale of the WRONG SIGN - a 65535-count error, an audible
        // click - and it survives any fixture that never happens to contain the rail. This one
        // does contain it.
        Check("the negative rail does not overflow into the wrong sign",
            G711.ToMuLaw(-32768) == 0x00 && G711.ToALaw(-32768) == 0x2A,
            $"mu 0x{G711.ToMuLaw(-32768):X2}, A 0x{G711.ToALaw(-32768):X2}");

        Check("a value past the clip point encodes as the clip point",
            G711.ToMuLaw(-32768) == G711.ToMuLaw(-32635)
            && G711.ToALaw(-32768) == G711.ToALaw(-32635));

        Check("the sign bit is the only difference between a sample and its negation",
            G711.ToMuLaw(1000) == 0xCE && G711.ToMuLaw(-1000) == 0x4E);

        // Half a sample is not a sample. Padding it would put a click at every packet boundary.
        Check("an odd trailing byte is dropped rather than padded",
            G711.Encode(new byte[] { 0, 0, 0 }, AudioKind.Pcmu).Length == 1);

        // ---- which of a menu to send ---------------------------------------------------
        //
        // cam-24's real shape: it leads with L16, which is uncompressed and would be 128 kbit/s
        // up from a phone. Taking the camera's first preference is the obvious implementation and
        // it is wrong on this fleet twice over - cam-26 leads with AAC, which would need an
        // encoder this project has never had.
        var offered = Sdp.Parse(string.Join("\r\n",
            "m=audio 0 RTP/AVP 97 100 8 0",
            "a=rtpmap:97 L16/8000",
            "a=rtpmap:100 MPEG4-GENERIC/16000",
            "a=rtpmap:8 PCMA/8000",
            "a=rtpmap:0 PCMU/8000",
            "a=sendonly")).Single();

        var chosen = Backchannel.Choose(offered);

        Check("G.711 is chosen over L16 and AAC, whatever the camera prefers",
            chosen is { Law: AudioKind.Pcma or AudioKind.Pcmu },
            chosen?.Summary ?? "(nothing)");

        // cam-23 wants 16 kHz and nothing else, so the rate is the camera's and never a constant.
        var sixteen = Sdp.Parse(string.Join("\r\n",
            "m=audio 0 RTP/AVP 0",
            "a=rtpmap:0 PCMU/16000",
            "a=sendonly")).Single();

        Check("the rate comes from the camera, not from an assumption that G.711 means 8 kHz",
            Backchannel.Choose(sixteen)?.Rate == 16000);

        // A backchannel this cannot drive is a real answer. Sending a format the camera never
        // offered and calling that support is the alternative.
        var unusable = Sdp.Parse(string.Join("\r\n",
            "m=audio 0 RTP/AVP 97",
            "a=rtpmap:97 L16/48000",
            "a=sendonly")).Single();

        Check("a backchannel offering nothing sendable is refused rather than guessed at",
            Backchannel.Choose(unusable) is null);

        // ---- the RTP header -------------------------------------------------------------
        var rtp = Backchannel.Packet(0, 0x1234, 0xDEADBEEF, 0xCAFEF00D, [0x11, 0x22], marker: true);

        Check("the RTP header is version 2 with the marker and payload type where they belong",
            rtp[0] == 0x80 && rtp[1] == 0x80,
            $"0x{rtp[0]:X2} 0x{rtp[1]:X2}");

        Check("and the sequence, timestamp and SSRC are big-endian in the right places",
            rtp[2] == 0x12 && rtp[3] == 0x34
            && rtp[4] == 0xDE && rtp[7] == 0xEF
            && rtp[8] == 0xCA && rtp[11] == 0x0D
            && rtp[12] == 0x11 && rtp[13] == 0x22 && rtp.Length == 14);

        // The marker means "a talkspurt starts here" and nothing else. Setting it on every packet
        // says every packet begins one, which is the same as saying nothing.
        Check("the marker is off unless this is the start of a burst",
            (Backchannel.Packet(8, 1, 0, 0, [0])[1] & 0x80) == 0);

        // A doorbell is heard AND answered on one camera, and neither half implies the other.
        // cam-21 on this fleet has a speaker, a backchannel and no microphone at all: it can
        // announce into a car park for ever and can never answer anybody.
        Check("a camera that can talk and cannot hear is not an intercom",
            !new CameraAudioReport("cam-21", "PARKING 1", "10.0.0.1")
            {
                Backchannel = true,
                Outputs = [new AudioOutput("AudioOutputToken", 50)]
            }.CanIntercom);

        Check("and one that can hear and cannot talk is not either",
            !new CameraAudioReport("cam-30", "BACK OFFICE", "10.0.0.1")
            {
                Inbound = [new AudioTrackFacts("substream", "PCMU", 8000, 1, null)]
            }.CanIntercom);

        Check("both, on the one camera, is",
            new CameraAudioReport("cam-26", "FRONT ENTRY", "10.0.0.1")
            {
                Backchannel = true,
                Outputs = [new AudioOutput("AudioOutputToken", 50)],
                Inbound = [new AudioTrackFacts("substream", "PCMA", 8000, 1, null)]
            }.CanIntercom);

        Check("both halves together are",
            new CameraAudioReport("cam-x", "x", "10.0.0.1")
            {
                Backchannel = true,
                Outputs = [new AudioOutput("AudioOutputToken", 50)]
            }.CanTalk);

        // G.711: the payload is the samples, nothing else.
        var g711 = AudioDepacketiser.For(odd)!;
        var unit = g711.Push(new byte[640], 1000, DateTimeOffset.Now).Single();

        Check("a G.711 packet is one access unit of one sample per byte",
            g711.Kind == AudioKind.Pcmu && unit.Samples == 640 && unit.Data.Length == 640);

        // AAC: the AU headers say where the units are. Two units in one packet with 13-bit
        // sizes means a 32-bit header section, so the payload starts four bytes in. Reading
        // sizelength wrongly shifts every boundary, which is why it comes from the fmtp.
        var aacMedia = Sdp.Parse(string.Join("\r\n",
            "m=audio 0 RTP/AVP 97",
            "a=rtpmap:97 MPEG4-GENERIC/16000",
            "a=fmtp:97 mode=AAC-hbr; sizelength=13; indexlength=3; indexdeltalength=3; config=1408"))
            .Single();

        var aac = (AacDepacketiser)AudioDepacketiser.For(aacMedia)!;

        Check("the AudioSpecificConfig is taken from the fmtp when the camera sends one",
            aac.Config is [0x14, 0x08]);

        byte[] payload = [0x00, 0x20, 0x00, 0x18, 0x00, 0x28, 1, 2, 3, 4, 5, 6, 7, 8];
        var units = aac.Push(payload, 5000, DateTimeOffset.Now).ToList();

        Check("an AAC packet carrying two access units yields two", units.Count == 2);

        Check("with the sizes the AU headers declared",
            units.Count == 2 && units[0].Data.Length == 3 && units[1].Data.Length == 5);

        Check("and the second one a frame later, not at the same instant",
            units.Count == 2 && units[1].RtpTimestamp == units[0].RtpTimestamp + 1024);

        Check("a config the camera did not send is derived from the declared rate",
            AacDepacketiser.AudioSpecificConfig(16000, 1) is [0x14, 0x08]);

        var noAudio = Fmp4Boxes(null);

        Check("a video-only file has one trak and one trex, exactly as before audio existed",
            Count(noAudio, "trak") == 1 && Count(noAudio, "trex") == 1);

        Check("and no sound handler at all", !noAudio.Contains("soun"));

        var withAac = Fmp4Boxes(new Fmp4Writer.AudioTrack(AudioKind.Aac, 16000, 1, [0x14, 0x08]));

        Check("an audio file has two traks and two trex boxes",
            Count(withAac, "trak") == 2 && Count(withAac, "trex") == 2);

        Check("AAC gets an mp4a sample entry with an esds inside it",
            withAac.Contains("mp4a") && withAac.Contains("esds"));

        Check("and a sound media header rather than a video one",
            withAac.Contains("smhd") && withAac.Contains("soun"));

        // G.711 describes itself; an esds would be describing a codec with nothing to say.
        var withAlaw = Fmp4Boxes(new Fmp4Writer.AudioTrack(AudioKind.Pcma, 8000, 1, []));

        Check("G.711 gets its own sample entry and no esds",
            withAlaw.Contains("alaw") && !withAlaw.Contains("esds"));

        Check("and mu-law is a different entry from A-law, not the same one",
            Fmp4Boxes(new Fmp4Writer.AudioTrack(AudioKind.Pcmu, 8000, 1, [])).Contains("ulaw"));

        var config = new OpenTrueViewConfig
        {
            Defaults = new RecordingOverrides { Continuous = true },
            Cameras =
            {
                new CameraConfig { Id = "cam-1", Host = "h" },
                new CameraConfig { Id = "cam-2", Host = "h", Tuning = new RecordingOverrides { RecordAudio = true } }
            }
        };

        Check("audio is off on a camera nobody opted in",
            !config.AudioEnabledFor(config.Cameras[0]));

        Check("and on for the one that was, without the other inheriting it",
            config.AudioEnabledFor(config.Cameras[1]) && !config.AudioEnabledFor(config.Cameras[0]),
            "a legal exposure must not spread by inheritance");

        static string Fmp4Boxes(Fmp4Writer.AudioTrack? audio)
        {
            using var buffer = new MemoryStream();

            byte[] sps = [0x67, 0x42, 0xc0, 0x1e, 0xd9, 0x00, 0xf0, 0x11, 0x7e, 0xf0, 0x11, 0x00, 0x00,
                          0x03, 0x00, 0x01, 0x00, 0x00, 0x03, 0x00, 0x32, 0x0f, 0x16, 0x2e, 0x48];
            byte[] pps = [0x68, 0xcb, 0x83, 0xcb, 0x20];

            new Fmp4Writer(buffer, "H264", [sps, pps], audio: audio).WriteInitSegment();

            // Box names are ASCII inside the binary; one byte per character means a 4CC search
            // cannot straddle a boundary.
            return string.Concat(buffer.ToArray().Select(b => (char)b));
        }

        static int Count(string haystack, string box)
        {
            var n = 0;
            for (var i = haystack.IndexOf(box, StringComparison.Ordinal); i >= 0;
                 i = haystack.IndexOf(box, i + 1, StringComparison.Ordinal)) n++;
            return n;
        }
    }

    /// <summary>
    /// Whether footage is being recorded, which the wall now tells a viewer.
    ///
    /// <para>Every check here is a way of telling somebody their property is being recorded when
    /// it is not - which is the most consequential thing this application can get wrong, because
    /// nobody discovers it until they go looking for footage that was never written.</para>
    /// </summary>
    private static void WhetherAnythingIsActuallyBeingRecorded()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            var config = new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = root },
                Cameras =
                {
                    new CameraConfig { Id = "cam-20", Host = "192.168.20.20" },
                    new CameraConfig { Id = "cam-25", Host = "192.168.20.25" }
                }
            };

            var now = DateTimeOffset.Now;
            var day = now.LocalDateTime.ToString("yyyy-MM-dd");

            var beating = new Heartbeat
            {
                Pid = 1,
                StartedAt = now.AddMinutes(-5),
                At = now,
                Cameras =
                [
                    new HeartbeatCamera("cam-20", Clips: true, Watching: true, KeepingSubstream: false),
                    new HeartbeatCamera("cam-25", Clips: true, Watching: true, KeepingSubstream: false)
                ]
            };

            // No recorder, nothing written.
            var cold = RecordingState.Read(config, now, () => null);

            Check("with no recorder running, nothing is called recording",
                cold.Cameras.All(c => !c.Writing && !c.Watching));

            Check("and that is reported once, at fleet level",
                cold.RecorderLooksStopped && !cold.RecorderRunning && !cold.AnyWriting);

            // A recorder running, nothing moving. This is the state the old model could not
            // express: perfectly healthy, and writing nothing at all.
            var quiet = RecordingState.Read(config, now, () => beating);

            Check("a recorder running with nothing moving is watching, not stopped",
                quiet.RecorderRunning && !quiet.RecorderLooksStopped
                && quiet.Cameras.All(c => c.Watching && !c.Writing),
                "silence under motion-triggered recording is an empty corridor, not a fault");

            Check("and how long it has been up is reported",
                quiet.RecorderUptime is { TotalMinutes: > 4 and < 6 });

            // ---- armed is not detecting ------------------------------------------------------
            //
            // The state six cameras were in for six hours on 2026-08-22, behind a green light:
            // open, armed, streaming, and with nothing able to notice anything. Watching stays
            // true, because it is true and it is what it always meant; what changes is that the
            // difference is now sayable at all.
            var blind = beating with
            {
                Cameras =
                [
                    new HeartbeatCamera("cam-20", Clips: true, Watching: true, KeepingSubstream: false,
                                        Detecting: false),
                    new HeartbeatCamera("cam-25", Clips: true, Watching: true, KeepingSubstream: false,
                                        Detecting: true)
                ]
            };

            var partly = RecordingState.Read(config, now, () => blind);

            Check("a camera that is armed and cannot detect anything is still reported as watching",
                partly.Cameras.Single(c => c.Camera == "cam-20").Watching,
                "the recorder does have it open - saying otherwise would be a second wrong answer");

            Check("but it is separately reported as armed and not detecting",
                partly.Cameras.Single(c => c.Camera == "cam-20").ArmedNotDetecting
                && !partly.Cameras.Single(c => c.Camera == "cam-25").ArmedNotDetecting);

            Check("and it is named once at fleet level rather than left to be spotted",
                partly.ArmedNotDetecting.Count == 1 && partly.ArmedNotDetecting[0] == "cam-20");

            // Not saying is not the same as saying no. A heartbeat written by a recorder from
            // before this field existed must not raise an alarm on a site that is recording
            // perfectly well - the same direction the stop-warning errs in.
            Check("a recorder that does not report detection at all raises no alarm",
                RecordingState.Read(config, now, () => beating).ArmedNotDetecting.Count == 0,
                "an older recorder is silent about this, which is not a report of failure");

            // A stopped recorder cannot be armed-and-blind: there is nothing armed.
            Check("a site with no recorder reports nothing armed and not detecting",
                cold.ArmedNotDetecting.Count == 0);

            // A heartbeat nobody has touched for a while is a recorder that died.
            var staleBeat = beating with { At = now - RecorderHeartbeat.Stale - TimeSpan.FromSeconds(5) };
            var stale = RecordingState.Read(config, now, () => staleBeat);

            Check("a heartbeat that stopped being written is a recorder that stopped",
                !stale.RecorderRunning && stale.RecorderLooksStopped
                && stale.Cameras.All(c => !c.Watching));

            // cam-20 starts writing a continuous segment.
            var contDir = Path.Combine(root, "cam-20", day, "continuous");
            Directory.CreateDirectory(contDir);
            var segment = Path.Combine(contDir, $"cont-{now.LocalDateTime:yyyyMMdd-HHmmss}.mp4");
            File.WriteAllBytes(segment, new byte[64]);

            var warm = RecordingState.Read(config, now, () => beating);

            Check("a camera written to a moment ago is recording",
                warm.Cameras.Single(c => c.Camera == "cam-20").Writing);

            Check("and one that has not been is watching rather than recording",
                warm.Cameras.Single(c => c.Camera == "cam-25") is { Writing: false, Watching: true });

            // The same tree, read well after that write.
            var laterAt = now + RecordingState.Fresh + TimeSpan.FromMinutes(5);
            var laterBeat = beating with { At = laterAt };
            var later = RecordingState.Read(config, laterAt, () => laterBeat);

            Check("a segment that stopped being written is no longer recording",
                !later.Cameras.Single(c => c.Camera == "cam-20").Writing,
                "a recorder that stops writing must not leave the light on");

            Check("and how long it has been quiet is reported",
                later.Cameras.Single(c => c.Camera == "cam-20").QuietFor > RecordingState.Fresh.TotalSeconds);

            // A motion clip counts too: a camera with the continuous tier off is still being
            // recorded whenever it is cutting a clip, and saying otherwise over live footage of
            // an incident in progress would be the worst possible moment to be wrong.
            var clipDir = Path.Combine(root, "cam-25", day);
            Directory.CreateDirectory(clipDir);
            File.WriteAllBytes(Path.Combine(clipDir, $"192_168_20_25-{now.LocalDateTime:yyyyMMdd-HHmmss}.mp4"),
                new byte[64]);

            Check("a clip being written counts as recording, not only a continuous segment",
                RecordingState.Read(config, now, () => beating).Cameras.Single(c => c.Camera == "cam-25").Writing);

            // ---- the open sidecar ------------------------------------------------------------
            //
            // Since 2026-09-04 a clip carries a sidecar from its first frame, marked open, so an
            // export can be cut from it while it is still recording. The check above wrote no
            // sidecar at all - so it passed for three months while REC never lit for a real
            // motion clip. Found 2026-12-20 by somebody watching a person cross the yard on a
            // tile that said "watching" the whole time.
            var openClip = Directory.EnumerateFiles(clipDir, "*.mp4").Single();
            File.WriteAllText(ClipIndex.SidecarFor(openClip), "{ \"Started\": \"2026-12-20T10:00:00Z\", \"Seconds\": 0, \"Open\": true }");

            var fromOpenSidecar = RecordingState.Read(config, now, () => beating).Cameras.Single(c => c.Camera == "cam-25");
            Check("a clip whose sidecar says open is a motion clip being cut, from an older recorder too",
                fromOpenSidecar is { Writing: true, Motion: true, Continuous: false });

            File.WriteAllText(ClipIndex.SidecarFor(openClip), "{ \"Started\": \"2026-12-20T10:00:00Z\", \"Seconds\": 12.5 }");
            Check("and one whose sidecar was rewritten at close is not",
                RecordingState.Read(config, now, () => beating).Cameras.Single(c => c.Camera == "cam-25") is { Motion: false });

            Check("a continuous segment is recording, and not motion",
                RecordingState.Read(config, now, () => beating).Cameras.Single(c => c.Camera == "cam-20")
                    is { Writing: true, Continuous: true, Motion: false });

            // ---- told, not read ----------------------------------------------------------------
            //
            // A recorder that reports clips is believed about whether one is open - and checked:
            // the file must be growing. A red light has to mean footage exists.
            HeartbeatCamera Told(string cam, DateTimeOffset? since, string? file, DateTimeOffset? ended = null) =>
                new(cam, Clips: true, Watching: true, KeepingSubstream: false, Detecting: true,
                    ClipSince: since, ClipFile: file, LastClipEnded: ended);

            var growing = Path.Combine(clipDir, "growing.mp4");
            File.WriteAllBytes(growing, new byte[64]);
            File.SetLastWriteTime(growing, now.LocalDateTime.AddSeconds(-3));

            var told = beating with
            {
                ReportsClips = true,
                Cameras = [Told("cam-25", now.AddSeconds(-40), growing), Told("cam-20", null, null)]
            };
            var toldState = RecordingState.Read(config, now, () => told);
            var toldCam = toldState.Cameras.Single(c => c.Camera == "cam-25");

            Check("a clip the recorder says is open, whose file is growing, is motion - with when it started",
                toldCam is { Motion: true, MotionFailing: false, Writing: true }
                && toldCam.MotionSince == now.AddSeconds(-40));

            File.SetLastWriteTime(growing, now.LocalDateTime.AddSeconds(-60));
            var stalled = RecordingState.Read(config, now, () => told).Cameras.Single(c => c.Camera == "cam-25");
            Check("a clip the recorder says is open whose file stopped growing is failing, never REC",
                stalled is { Motion: false, MotionFailing: true },
                "the disk is the evidence; the recorder's word alone could hide a full disk");

            var justOpened = told with { Cameras = [Told("cam-25", now.AddSeconds(-2), Path.Combine(clipDir, "not-yet.mp4"))] };
            Check("a clip opened a moment ago is motion before its first fragment reaches the disk",
                RecordingState.Read(config, now, () => justOpened).Cameras.Single(c => c.Camera == "cam-25")
                    is { Motion: true, MotionFailing: false });

            var closed = told with { Cameras = [Told("cam-25", null, null, ended: now.AddMinutes(-4))] };
            var closedCam = RecordingState.Read(config, now, () => closed).Cameras.Single(c => c.Camera == "cam-25");
            Check("a recorder that says no clip is open is believed over an old open sidecar",
                closedCam is { Motion: false, MotionFailing: false });
            Check("and last motion is reported, for 'watching · motion 4m'",
                closedCam.LastMotion is { } lm && lm >= now.AddMinutes(-4));

            File.Delete(growing);

            // The nudge that makes the beat immediate: several collapse into one wake.
            RecorderHeartbeat.Nudge();
            RecorderHeartbeat.Nudge();
            var woke = RecorderHeartbeat.WaitForNudgeAsync(TimeSpan.FromMilliseconds(200), CancellationToken.None).GetAwaiter().GetResult();
            var again = RecorderHeartbeat.WaitForNudgeAsync(TimeSpan.FromMilliseconds(50), CancellationToken.None).GetAwaiter().GetResult();
            Check("a clip opening wakes the heartbeat at once, and repeated nudges are one write",
                woke && !again);

            // The verdict follows the recorder, never the configuration. Under motion-triggered
            // recording an empty tree is the normal state of a quiet site, so a rule that read
            // anything into it would fire on every well-behaved installation - and stay silent on
            // the one where the recorder died overnight, which is the failure that matters.
            var off = new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = Path.Combine(root, "empty") },
                Defaults = new RecordingOverrides { Continuous = false },
                Cameras = { new CameraConfig { Id = "cam-20", Host = "192.168.20.20" } }
            };

            var beatingOnly = new Heartbeat
            {
                Pid = 1, StartedAt = now.AddMinutes(-1), At = now,
                Cameras = [new HeartbeatCamera("cam-20", Clips: true, Watching: true, KeepingSubstream: false)]
            };

            Check("an empty footage tree with a recorder running is not a stopped recorder",
                !RecordingState.Read(off, now, () => beatingOnly).RecorderLooksStopped,
                "nothing has moved, which is what a quiet site looks like");

            Check("and the same empty tree with no recorder is",
                RecordingState.Read(off, now, () => null).RecorderLooksStopped);

            // A disabled camera is not a camera that has stopped recording.
            var disabled = new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = Path.Combine(root, "empty") },
                Cameras = { new CameraConfig { Id = "cam-99", Host = "192.168.20.99", Enabled = false } }
            };

            Check("a disabled camera is not reported at all",
                RecordingState.Read(disabled, now, () => null).Cameras.Count == 0 &&
                !RecordingState.Read(disabled, now, () => null).RecorderLooksStopped);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// The time-of-day filter, which is the one control on the archive page that can hide
    /// evidence. Every check here is a way of hiding a clip that should have been listed.
    /// </summary>
    private static void TheArchiveNarrowsByTimeOfDay()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            var config = new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = root },
                Cameras = { new CameraConfig { Id = "cam-23", Host = "192.168.20.23" } }
            };

            var today = DateTime.Today;
            var dir = Path.Combine(root, "cam-23", today.ToString("yyyy-MM-dd"));
            Directory.CreateDirectory(dir);

            // Local DateTime throughout, so the offset is whatever this machine is really on.
            ClipEntry Made(int h, int m, double seconds) => new()
            {
                Started = new DateTimeOffset(today.AddHours(h).AddMinutes(m)),
                Seconds = seconds
            };

            var open = new TimeOnly(22, 0);
            var close = new TimeOnly(6, 0);

            Check("a clip inside an overnight window is listed",
                ClipIndex.Within(Made(23, 30, 60), open, close));

            Check("and one on the far side of midnight, which is the same night",
                ClipIndex.Within(Made(2, 15, 60), open, close));

            Check("a clip in the afternoon is not",
                !ClipIndex.Within(Made(14, 0, 60), open, close));

            // The reason the test is overlap and not start. Motion merges on this fleet, so a
            // clip can be ten minutes long, and the one running at the moment being asked about
            // is the one somebody wants.
            Check("a clip that starts before the window but runs into it is listed",
                ClipIndex.Within(Made(21, 57, 7 * 60), open, close),
                "21:57 + 7m should reach 22:00");

            Check("and one that ends just before it is not",
                !ClipIndex.Within(Made(21, 40, 5 * 60), open, close));

            // A daytime window, so the wrap is not doing the work.
            var nine = new TimeOnly(9, 0);
            var five = new TimeOnly(17, 0);

            Check("a plain daytime window keeps what is inside it",
                ClipIndex.Within(Made(12, 0, 60), nine, five));

            Check("and drops what is outside it",
                !ClipIndex.Within(Made(3, 0, 60), nine, five) &&
                !ClipIndex.Within(Made(19, 0, 60), nine, five));

            // Both of these would be a filter that quietly answers "nothing".
            Check("no window means no filtering",
                ClipIndex.Within(Made(3, 0, 60), null, null) &&
                ClipIndex.Within(Made(3, 0, 60), open, null));

            Check("a window with both ends the same is a whole day, not an empty one",
                ClipIndex.Within(Made(3, 0, 60), nine, nine));

            // A clip being written has no length yet, so a naive overlap test gives it zero
            // width and it vanishes - the one clip nobody can afford to lose from a listing.
            Check("a clip still recording is not filtered away for having no length",
                ClipIndex.Within(Made(23, 0, 0), open, close),
                "a zero-length clip inside the window must still be listed");

            // And end to end through Query, where the filter has to happen before the cap.
            foreach (var (h, m) in new[] { (2, 0), (10, 0), (14, 0), (23, 0) })
            {
                var path = Path.Combine(dir, $"192_168_20_23-{today:yyyyMMdd}-{h:00}{m:00}00.mp4");
                File.WriteAllBytes(path, new byte[1024]);
                File.SetLastWriteTime(path, DateTime.Now.AddMinutes(-30));
            }

            var overnight = ClipIndex.Query(config, fromTime: open, toTime: close);

            Check("Query applies the window across every day in range",
                overnight.Count == 2, $"count={overnight.Count}");

            // The point of filtering in the store rather than in the page: the limit is a cap on
            // what comes back, so a page filtering afterwards filters what survived the cap.
            var capped = ClipIndex.Query(config, limit: 2, fromTime: open, toTime: close);

            Check("and the cap is spent on clips that matched, not on ones that did not",
                capped.Count == 2 &&
                capped.All(c => c.Started.LocalDateTime.Hour is 23 or 2),
                string.Join(" ", capped.Select(c => c.Started.LocalDateTime.ToString("HH:mm"))));

            var poster = ClipIndex.Poster(config, "cam-23");

            Check("a camera's poster is its newest clip",
                poster is not null && poster.EndsWith("230000.mp4", StringComparison.Ordinal), poster);

            Check("and a camera with no footage has none",
                ClipIndex.Poster(config, "cam-99") is null);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// The unwindowed listing walks day folders newest-first and stops once the limit is met -
    /// but always reads <b>one more day</b> past the folder that met it. A clip is filed by the
    /// day its trigger fired while its sidecar's Started reaches a pre-roll earlier, so a clip
    /// filed just after midnight starts before it, and the next-older folder can hold an entry
    /// newer than one already collected. Remove the slack and this check fails on exactly that
    /// clip.
    /// </summary>
    private static void TheNewestFirstListingReadsOneDayPastItsLimit()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            var config = new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = root },
                Cameras = { new CameraConfig { Id = "cam-22", Host = "192.168.20.22" } }
            };

            var today = DateTime.Today;
            var yesterday = today.AddDays(-1);

            // Filed today: one ordinary clip, and one whose trigger fired seconds after midnight
            // so its pre-roll puts its Started at 23:59:52 the day before.
            Write(config, today, "080000", started: today.AddHours(8));
            Write(config, today, "000003", started: today.AddSeconds(-8));

            // Filed yesterday: a clip that started *after* that pre-rolled one.
            Write(config, yesterday, "235958", started: yesterday.AddHours(23).AddMinutes(59).AddSeconds(58));

            // And an older day the limited listing has no reason ever to open.
            Write(config, today.AddDays(-2), "120000", started: today.AddDays(-2).AddHours(12));

            var top = ClipIndex.Query(config, limit: 2);

            Check("the newest two include the clip from the folder past the limit",
                top.Count == 2 &&
                top[0].Started.LocalDateTime.Hour == 8 &&
                top[1].Started.LocalDateTime is { Hour: 23, Minute: 59, Second: 58 },
                string.Join(" ", top.Select(c => c.Started.LocalDateTime.ToString("MM-dd HH:mm:ss"))));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }

        static void Write(OpenTrueViewConfig config, DateTime day, string hms, DateTime started)
        {
            var dir = Path.Combine(config.Storage.Root, "cam-22", day.ToString("yyyy-MM-dd"));
            Directory.CreateDirectory(dir);

            var path = Path.Combine(dir, $"192_168_20_22-{day:yyyyMMdd}-{hms}.mp4");
            File.WriteAllBytes(path, new byte[128]);
            File.SetLastWriteTime(path, DateTime.Now.AddHours(-1));

            ClipIndex.WriteSidecar(new ClipResult(path, new DateTimeOffset(started),
                Frames: 10, Fragments: 1, Bytes: 128, Trigger: "pixel")
            {
                Length = TimeSpan.FromSeconds(30)
            });
        }
    }

    /// <summary>
    /// The archive listing, including the case that matters most: a clip with no sidecar. Every
    /// clip recorded before the index existed is in that state, and an archive that hides them
    /// is worse than one that lists them thinly - the whole point of an evidence store is that
    /// nothing quietly disappears from it.
    /// </summary>
    private static void TheArchiveListsClipsWithAndWithoutAnIndexEntry()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            var config = new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = root },
                Cameras = { new CameraConfig { Id = "cam-22", Host = "192.168.20.22" } }
            };

            var day = DateTime.Today.ToString("yyyy-MM-dd");
            var dir = Path.Combine(root, "cam-22", day);
            Directory.CreateDirectory(dir);

            // One clip with a sidecar, written the way the recorder writes it.
            var indexed = Path.Combine(dir, $"192_168_20_22-{DateTime.Today:yyyyMMdd}-120010.mp4");
            File.WriteAllBytes(indexed, new byte[4096]);

            // Constructed from a local DateTime so the offset is whatever this machine is really
            // on, DST included. Pinning it to BaseUtcOffset throws for half the year.
            ClipIndex.WriteSidecar(new ClipResult(indexed,
                new DateTimeOffset(DateTime.Today.AddHours(12)),
                Frames: 240, Fragments: 8, Bytes: 4096, Trigger: "Human")
            {
                Length = TimeSpan.FromSeconds(42.5),
                TriggerAt = TimeSpan.FromSeconds(10.4),
                Width = 3840,
                Height = 2160,
                Codec = "H265"
            });

            // One without, as every clip recorded before this existed will be. Its write time is
            // pushed back, because "no sidecar" alone no longer says which kind of clip this is:
            // one written minutes ago and never closed is an abandoned clip, and one written a
            // second ago is a clip being recorded right now.
            var bare = Path.Combine(dir, $"192_168_20_22-{DateTime.Today:yyyyMMdd}-130000.mp4");
            File.WriteAllBytes(bare, new byte[2048]);
            File.SetLastWriteTime(bare, DateTime.Now.AddMinutes(-10));

            // And one being written right now: no sidecar yet, touched a moment ago.
            var live = Path.Combine(dir, $"192_168_20_22-{DateTime.Today:yyyyMMdd}-140000.mp4");
            File.WriteAllBytes(live, new byte[1024]);

            // And a stray file that is not a clip at all.
            File.WriteAllText(Path.Combine(dir, "notes.txt"), "not a clip");

            var clips = ClipIndex.Query(config);

            Check("every clip is listed and nothing else is", clips.Count == 3, $"count={clips.Count}");
            Check("newest first", clips[0].Started > clips[1].Started);

            Check("a clip written a moment ago and not yet closed is marked as recording",
                clips.Single(c => c.Path == live).Recording);

            // The distinction that matters: both have no sidecar and no length, and only one of
            // them is going to get better on its own.
            Check("and one left unclosed long ago is not",
                !clips.Single(c => c.Path == bare).Recording);

            Check("a closed clip is never marked as recording",
                !clips.Single(c => c.Path == indexed).Recording);

            var one = clips.Single(c => c.Path == indexed);
            Check("the sidecar carries what only the recorder knew",
                one.FromSidecar && one.Frames == 240 && one.Trigger == "Human"
                && one.Width == 3840 && Math.Abs(one.TriggerAt - 10.4) < 0.001,
                $"frames={one.Frames} trigger={one.Trigger} at={one.TriggerAt}");

            Check("and the clip's real size wins over the recorded one", one.Bytes == 4096);

            var two = clips.Single(c => c.Path == bare);
            Check("a clip with no sidecar is still listed", !two.FromSidecar && two.Bytes == 2048);
            Check("with its time recovered from its name",
                two.Started.ToLocalTime().Hour == 13 && two.Started.ToLocalTime().Minute == 0,
                two.Started.ToLocalTime().ToString("HH:mm"));

            Check("a clip is addressable by a stable id", ClipIndex.Find(config, one.Id)?.Path == indexed, one.Id);

            // The id arrives from a URL, so it is hostile until proven otherwise.
            string[] hostile =
            [
                "cam-22/../../windows/system32/config/sam",
                "../cam-22/" + day + "/x.mp4",
                "cam-22/" + day + "/../../../secret.mp4",
                "cam-99/" + day + "/clip.mp4",
                "cam-22/not-a-date/clip.mp4",
                "cam-22/" + day + "/clip.txt"
            ];

            Check("and a crafted id resolves to nothing",
                hostile.All(h => ClipIndex.Find(config, h) is null),
                string.Join(" | ", hostile.Where(h => ClipIndex.Find(config, h) is not null)));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// The continuous timeline: how long each segment is held to run, and - the part that matters
    /// for review - that the space between two of them survives as a gap. A timeline that smoothed
    /// segments into one bar would tell a reviewer they had looked at a stretch of the day that
    /// was never recorded, which is the worst thing an evidence tool can do.
    /// </summary>
    private static void TheTimelineMeasuresSegmentsAndKeepsTheGaps()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            var config = new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = root },
                Cameras = { new CameraConfig { Id = "cam-32", Host = "192.168.20.32" } }
            };

            var today = DateTime.Today;
            var day = DateOnly.FromDateTime(today);
            var dir = Path.Combine(root, "cam-32", day.ToString("yyyy-MM-dd"), OpenTrueViewConfig.ContinuousFolder);
            Directory.CreateDirectory(dir);

            // Three segments: two a minute and a half long, and a nineteen-minute gap between the
            // second and the third. This is the real shape measured on cam-32, where the recorder
            // was started and stopped several times in a morning.
            void Segment(string time, double seconds)
            {
                var path = Path.Combine(dir, $"cont-{today:yyyyMMdd}-{time}.mp4");
                File.WriteAllBytes(path, new byte[1024]);
                File.SetLastWriteTime(path,
                    DateTime.ParseExact($"{today:yyyyMMdd}-{time}", "yyyyMMdd-HHmmss", null).AddSeconds(seconds));
            }

            Segment("083021", 90);
            Segment("083321", 96);
            Segment("085148", 97);

            // Not a segment, and a clip sitting in the day folder above must not be picked up either.
            File.WriteAllText(Path.Combine(dir, "notes.txt"), "not footage");

            var segments = ContinuousIndex.Query(config, "cam-32", day);

            Check("every segment is listed, oldest first and nothing else",
                segments.Count == 3 && segments[0].Started < segments[1].Started,
                $"count={segments.Count}");

            Check("a segment runs until it was last written, not until the next one starts",
                Math.Abs(segments[0].Seconds - 90) < 1.5 && Math.Abs(segments[1].Seconds - 96) < 1.5,
                $"{segments[0].Seconds:0.#}s, {segments[1].Seconds:0.#}s");

            Check("so the gap between segments survives as a gap",
                (segments[2].Started - segments[1].Ended).TotalMinutes > 16,
                $"{(segments[2].Started - segments[1].Ended).TotalMinutes:0.#} minutes");

            Check("the day is offered because it has footage",
                FootageCalendar.For(config, "cam-32").Any(d => d.Day == day));

            Check("a segment is addressable by a stable id",
                ContinuousIndex.Find(config, segments[0].Id)?.Path == segments[0].Path, segments[0].Id);

            // The id arrives from a URL, so it is hostile until proven otherwise - the same rule
            // and the same shapes as the clip archive's.
            var dayText = day.ToString("yyyy-MM-dd");
            string[] hostile =
            [
                $"cam-32/{dayText}/continuous/../../../../windows/win.ini",
                $"cam-32/{dayText}/clips/cont-{today:yyyyMMdd}-083021.mp4",
                $"cam-99/{dayText}/continuous/cont-{today:yyyyMMdd}-083021.mp4",
                $"cam-32/not-a-date/continuous/cont-{today:yyyyMMdd}-083021.mp4",
                $"cam-32/{dayText}/continuous/notcont-083021.mp4",
                $"cam-32/{dayText}/continuous/cont-{today:yyyyMMdd}-083021.txt"
            ];

            Check("and a crafted id resolves to nothing",
                hostile.All(h => ContinuousIndex.Find(config, h) is null),
                string.Join(" | ", hostile.Where(h => ContinuousIndex.Find(config, h) is not null)));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// The storage rate, and the mistake it was written to avoid.
    ///
    /// Dividing a day's footage by 24 hours assumes the recorder ran all day, and dividing today's
    /// by the hours since midnight assumes it started at midnight. The first soak started at 16:11
    /// and the second assumption reported 66 GB/day for a fleet writing 210 - an understatement of
    /// three times, on the one number an admin uses to size a disk. The continuous tier is the
    /// honest clock: fixed-length segments, written only while the recorder is up.
    /// </summary>
    private static void StorageIsMeasuredAgainstRecordingTimeNotTheCalendar()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            var config = new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = root, RetentionDays = 30, ContinuousRetentionDays = 14 },
                Defaults = new RecordingOverrides { SegmentMinutes = 5 },
                Cameras =
                {
                    new CameraConfig { Id = "cam-a", Host = "192.168.20.1" },
                    new CameraConfig { Id = "cam-b", Host = "192.168.20.2" }
                }
            };

            var day = DateOnly.FromDateTime(DateTime.Today);
            var dayText = day.ToString("yyyy-MM-dd");

            // Two cameras, six 5-minute segments each: half an hour of recording, not a day.
            foreach (var cam in new[] { "cam-a", "cam-b" })
            {
                var contDir = Path.Combine(root, cam, dayText, OpenTrueViewConfig.ContinuousFolder);
                Directory.CreateDirectory(contDir);

                for (var i = 0; i < 6; i++)
                    File.WriteAllBytes(Path.Combine(contDir, $"cont-{DateTime.Today:yyyyMMdd}-0{i}0000.mp4"),
                        new byte[10_000_000]);          // 10 MB each -> 120 MB of continuous

                File.WriteAllBytes(Path.Combine(root, cam, dayText, $"192_168_20_1-{DateTime.Today:yyyyMMdd}-010000.mp4"),
                    new byte[60_000_000]);              // 60 MB of clip each -> 120 MB
            }

            var use = StorageUsage.Measure(config);

            Check("recording time comes from the segments, not the clock",
                Math.Abs(use.RecordedHours - 0.5) < 0.01, $"{use.RecordedHours:0.###}h");

            // 240 MB in half an hour is 11.5 GB/day, not the 0.24 GB/day a calendar day would say.
            Check("so the rate is per 24 hours of recording",
                Math.Abs(use.GbPerDay - 11.52) < 0.2, $"{use.GbPerDay:0.00} GB/day");

            Check("and the two tiers are still told apart",
                Math.Abs(use.ClipGbPerDay - 5.76) < 0.1 && Math.Abs(use.ContinuousGbPerDay - 5.76) < 0.1,
                $"clips {use.ClipGbPerDay:0.0}, continuous {use.ContinuousGbPerDay:0.0}");

            // 5.76 GB/day of clips for 30 days plus 5.76 for 14 = 253 GB.
            Check("the policy is priced at that rate",
                Math.Abs(use.HeldAtPolicyGb(30, 14) - 253) < 5, $"{use.HeldAtPolicyGb(30, 14):0} GB");

            var empty = StorageUsage.Measure(new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = Path.Combine(root, "nothing-here") }
            });

            Check("and a site with no footage quotes no rate", !empty.Reliable && empty.GbPerDay == 0);

            Check("a window measured off segments says so",
                use.MeasuredFrom == RecordedFrom.Segments, use.MeasuredFrom.ToString());

            MotionOnlyFootageIsStillTimed();
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// The case that broke the storage rate for two days without anybody noticing: <b>a day with
    /// clips and no segments</b>, which is what every day looks like since the substream stopped
    /// being kept.
    ///
    /// <para>It answered zero recording hours while its bytes stayed in the numerator, so the
    /// fleet-wide rate became every day's clips divided by whatever hours the last continuous
    /// footage happened to represent - on this site, the twelve hours of a soak in August. It grew
    /// every day, because the numerator grew and the denominator was frozen, and it was read three
    /// times as a worsening trend. It reported 469 GB/day for a site writing about 80.</para>
    ///
    /// <para>The old fixture could not catch it, and that is the lesson worth carrying: it wrote
    /// segments alongside its clips, so it only ever exercised the tier this site no longer has.
    /// <b>A fixture that always supplies the thing being divided by cannot find a division by
    /// zero.</b></para>
    /// </summary>
    private static void MotionOnlyFootageIsStillTimed()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            var config = new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = root, RetentionDays = 30, ContinuousRetentionDays = 14 },
                Defaults = new RecordingOverrides { SegmentMinutes = 5 },
                Cameras = { new CameraConfig { Id = "cam-a", Host = "192.168.20.1" } }
            };

            // Yesterday rather than today, so the span is the whole of what was written and not
            // extended to now - the two cases are different and this is the simpler one.
            var day = DateOnly.FromDateTime(DateTime.Today.AddDays(-1));
            var dayDir = Path.Combine(root, "cam-a", day.ToString("yyyy-MM-dd"));
            Directory.CreateDirectory(dayDir);

            // Four clips of 10 MB spanning six hours. No continuous folder at all - which is what
            // a motion-first site writes, and what the old fixture never modelled.
            for (var i = 0; i < 4; i++)
            {
                var path = Path.Combine(dayDir, $"192_168_20_1-{day:yyyyMMdd}-0{i}0000.mp4");
                File.WriteAllBytes(path, new byte[10_000_000]);
                File.SetLastWriteTime(path, day.ToDateTime(new TimeOnly(2 + i * 2, 0)));
            }

            var use = StorageUsage.Measure(config);

            Check("a day of clips with no segments is still given a recording time",
                Math.Abs(use.RecordedHours - 6) < 0.05, $"{use.RecordedHours:0.##}h");

            // 40 MB over six hours is 0.16 GB/day. Divided by zero hours it was nothing at all,
            // and every byte of it landed in a fleet total measured against somebody else's clock.
            Check("so its bytes are divided by its own hours rather than by another day's",
                Math.Abs(use.GbPerDay - 0.16) < 0.01, $"{use.GbPerDay:0.###} GB/day");

            // The weaker clock has to announce itself, or a page quotes it as though it were the
            // exact one. Weakest-of, not commonest-of: a window that is partly spans is only as
            // good as the spans in it.
            Check("and it says which clock it used, because the two are not equally good",
                use.MeasuredFrom == RecordedFrom.ClipSpan, use.MeasuredFrom.ToString());

            // Bounded above by the calendar however the files are stamped: a clock that went
            // backwards, or a file copied in from another day, must not manufacture a 40-hour day
            // and halve the rate.
            var stray = Path.Combine(dayDir, $"192_168_20_1-{day:yyyyMMdd}-235959.mp4");
            File.WriteAllBytes(stray, new byte[1000]);
            File.SetLastWriteTime(stray, day.ToDateTime(new TimeOnly(2, 0)).AddDays(3));

            Check("and a day can never be longer than a day, whatever a file's stamp says",
                StorageUsage.Measure(config).RecordedHours <= 24.0001,
                $"{StorageUsage.Measure(config).RecordedHours:0.##}h");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// Retention deletes footage, so its blast radius is worth pinning down. It must ignore
    /// anything that is not a dated folder belonging to a configured camera - a stray
    /// directory, exported evidence, or a camera someone removed from the config.
    /// </summary>
    private static void RetentionOnlyTouchesDatedCameraFolders()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            var config = new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = root, RetentionDays = 30, MinFreeGb = 0 },
                Cameras = { new CameraConfig { Id = "cam-22", Host = "192.168.20.22" } }
            };

            var old = DateTime.Today.AddDays(-90).ToString("yyyy-MM-dd");
            var recent = DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd");

            string[] shouldGo = [Path.Combine(root, "cam-22", old)];
            string[] shouldStay =
            [
                Path.Combine(root, "cam-22", recent),          // inside the retention window
                Path.Combine(root, "cam-22", "exported"),       // not a date
                Path.Combine(root, "cam-99", old)               // not a configured camera
            ];

            foreach (var dir in shouldGo.Concat(shouldStay))
            {
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, "clip.mp4"), new byte[1024]);
            }

            Retention.Sweep(config);

            Check("expired footage is deleted", shouldGo.All(d => !Directory.Exists(d)));
            Check("everything else is left alone", shouldStay.All(Directory.Exists),
                string.Join(", ", shouldStay.Where(d => !Directory.Exists(d)).Select(Path.GetFileName)));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// The two tiers expire on separate clocks, and the whole value of separating them is this
    /// middle case: a day past the substream cutoff but inside the clip cutoff must lose the
    /// bulky continuous footage and keep the evidence. Getting this backwards either bins
    /// evidence early or lets ten-times-the-volume substream footage outlive what it insures.
    /// </summary>
    private static void ContinuousExpiresBeforeClips()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            var config = new OpenTrueViewConfig
            {
                Storage = new StorageOptions
                {
                    Root = root, RetentionDays = 30, ContinuousRetentionDays = 7, MinFreeGb = 0
                },
                Cameras = { new CameraConfig { Id = "cam-22", Host = "192.168.20.22" } }
            };

            string Day(int daysAgo) => DateTime.Today.AddDays(-daysAgo).ToString("yyyy-MM-dd");

            // 20 days back: past the 7-day substream cutoff, inside the 30-day clip cutoff.
            var middleClips = Path.Combine(root, "cam-22", Day(20));
            var middleContinuous = Path.Combine(middleClips, OpenTrueViewConfig.ContinuousFolder);

            // 40 days back: past both.
            var oldClips = Path.Combine(root, "cam-22", Day(40));
            var oldContinuous = Path.Combine(oldClips, OpenTrueViewConfig.ContinuousFolder);

            // 2 days back: inside both.
            var freshClips = Path.Combine(root, "cam-22", Day(2));
            var freshContinuous = Path.Combine(freshClips, OpenTrueViewConfig.ContinuousFolder);

            foreach (var dir in new[]
                     { middleContinuous, oldContinuous, freshContinuous })
            {
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, "cont.mp4"), new byte[2048]);
                File.WriteAllBytes(Path.Combine(Directory.GetParent(dir)!.FullName, "clip.mp4"), new byte[1024]);
            }

            Retention.Sweep(config);

            Check("substream footage past its own cutoff is deleted", !Directory.Exists(middleContinuous));
            Check("the clips from that same day are kept", Directory.Exists(middleClips)
                && File.Exists(Path.Combine(middleClips, "clip.mp4")));

            Check("a day past both cutoffs goes entirely", !Directory.Exists(oldClips));

            Check("a recent day is untouched",
                Directory.Exists(freshContinuous) && Directory.Exists(freshClips));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }


    /// <summary>
    /// The space pass, which until now had never run anywhere. Age expiry can be exercised by
    /// backdating a folder name; this half only fires on a volume that is genuinely nearly full,
    /// and it is the half that deletes footage which has <i>not</i> expired. Everything it does
    /// is a judgement about what is least bad to lose, so all four judgements are pinned here:
    /// the substream tier goes before the evidence, the oldest goes before the newest, today is
    /// never a candidate, and it stops the moment the floor is met rather than tidying onwards.
    ///
    /// One byte of file stands for one gigabyte of footage, so the floor the sweep reads out of
    /// the config is the real <c>minFreeGb</c> and the arithmetic is the fleet's.
    /// </summary>
    private static void TheSpacePassShedsTheSubstreamTierFirst()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            var config = new OpenTrueViewConfig
            {
                // Nothing here is anywhere near expiry: every folder is inside both windows, so
                // anything deleted was deleted for space and for no other reason.
                Storage = new StorageOptions
                {
                    Root = root, RetentionDays = 30, ContinuousRetentionDays = 14, MinFreeGb = 20
                },
                Cameras = { new CameraConfig { Id = "cam-22", Host = "192.168.20.22" } }
            };

            string Clips(int daysAgo) =>
                Path.Combine(root, "cam-22", DateTime.Today.AddDays(-daysAgo).ToString("yyyy-MM-dd"));

            string Continuous(int daysAgo) => Path.Combine(Clips(daysAgo), OpenTrueViewConfig.ContinuousFolder);

            foreach (var daysAgo in new[] { 0, 1, 2 })
            {
                Directory.CreateDirectory(Continuous(daysAgo));
                File.WriteAllBytes(Path.Combine(Clips(daysAgo), "clip.mp4"), new byte[10]);
                File.WriteAllBytes(Path.Combine(Continuous(daysAgo), "cont.mp4"), new byte[5]);
            }

            // 50 GB of volume against 45 GB written, so it opens 15 GB under the 20 GB floor.
            const long Gb = 1024L * 1024 * 1024;
            var env = new SweepEnvironment(
                () => DateTime.Today,
                (_, notionallyFreed) =>
                    (50 - (RetentionDrill.DirectoryBytes(root) - notionallyFreed)) * Gb);

            var plan = Retention.Sweep(config, dryRun: true, env);

            Check("a dry run under space pressure costs the whole plan, not the first folder",
                plan.Notes.Count(n => n.StartsWith("would delete")) == 3,
                $"{plan.Notes.Count(n => n.StartsWith("would delete"))} folder(s) named");

            Check("and a dry run deletes nothing", Directory.Exists(Clips(2)));

            var result = Retention.Sweep(config, dryRun: false, env);

            Check("the substream tier is shed before any evidence",
                !Directory.Exists(Continuous(1)) && Directory.Exists(Clips(1))
                    && File.Exists(Path.Combine(Clips(1), "clip.mp4")));

            Check("the oldest day goes first when clips have to go at all",
                !Directory.Exists(Clips(2)));

            Check("today is never a candidate, however full the volume",
                Directory.Exists(Clips(0)) && Directory.Exists(Continuous(0)));

            Check("it stops at the floor rather than carrying on tidying",
                RetentionDrill.DirectoryBytes(root) == 25 && result.DirectoriesRemoved == 3,
                $"{result.DirectoriesRemoved} removed, {RetentionDrill.DirectoryBytes(root)} GB held");

            Check("and it says the floor is what drove it",
                result.Notes.Any(n => n.Contains("free-space floor")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// A fortnight of operation, run for real against backdated folders. The policy has never
    /// deleted anything on this site, so the only thing that had ever been established about it
    /// is that it does not throw. What matters is that the tree stops growing at the written
    /// policy and then stays there, day after day, rather than creeping or collapsing.
    /// </summary>
    private static void AFortnightOfOperationSettlesAtTheWrittenPolicy()
    {
        var config = new OpenTrueViewConfig
        {
            Storage = new StorageOptions
            {
                Root = "unused - the drill supplies its own",
                RetentionDays = 7,
                ContinuousRetentionDays = 3,
                MinFreeGb = 0
            },

            // Said out loud, because this check is about the two clocks running separately and
            // there is no second clock to watch unless something writes the second tier. It used
            // to be implicit: the drill wrote a continuous folder for every camera whatever the
            // config said, so this passed on a fleet that keeps no substream - which is every
            // fleet by default since the recording model was settled.
            Defaults = new RecordingOverrides { Continuous = true },

            Cameras =
            {
                new CameraConfig { Id = "cam-22", Host = "192.168.20.22" },
                new CameraConfig { Id = "cam-26", Host = "192.168.20.26" }
            }
        };

        // Room to spare, so nothing here is the space pass - this is the age clock alone.
        var drill = RetentionDrill.Run(config, days: 20, diskGb: 100_000);

        try
        {
            var last = drill.Days[^1];

            // Eight dates for a seven-day policy, and that fencepost is deliberate. A folder
            // dated exactly seven days ago holds footage between seven and eight days old;
            // deleting it on the seventh day would bin evidence a few hours early, which is the
            // failure that cannot be undone. It expires the following day instead.
            Check("the tree settles at the written clip policy",
                last.ClipDays == config.Storage.RetentionDays + 1,
                $"{last.ClipDays} day(s) held");

            Check("and at the written continuous policy, separately",
                last.ContinuousDays == config.Storage.ContinuousRetentionDays + 1,
                $"{last.ContinuousDays} day(s) held");

            Check("nothing older than the policy survives twenty days of sweeping",
                last.OldestAgeDays == config.Storage.RetentionDays,
                $"oldest is {last.OldestAgeDays} days");

            Check("it settles rather than creeping",
                drill.SteadyFrom is { } s && (last.Date - s.Date).TotalDays >= 10,
                drill.SteadyFrom is null ? "never settled" : $"settled {drill.SteadyFrom.Date:yyyy-MM-dd}");

            Check("and with room to spare the space pass never fires", !drill.SpacePassFired);
        }
        finally
        {
            try { Directory.Delete(drill.Root, recursive: true); } catch { }
        }
    }


    /// <summary>
    /// The same drill against a fleet that does not keep its substream - which is every fleet by
    /// default, and this site since 2026-08-21.
    ///
    /// <para>The space pass sheds continuous footage first because it is the expendable tier by
    /// design. A fixture that writes that tier whatever the config says therefore hands the sweep
    /// something cheap to sacrifice, and reports a squeeze that costs a safety net. With no
    /// substream the oldest thing the sweep can reach for is a day folder of motion clips - the
    /// evidence - which is a different answer to the only question this drill is ever asked.</para>
    ///
    /// <para>It is the storage rate's bug in a second place: <i>a fixture that always supplies the
    /// tier being divided by, or sacrificed, cannot find out what happens when it is gone.</i></para>
    /// </summary>
    private static void AMotionFirstFleetHasNoExpendableTierToShed()
    {
        var config = new OpenTrueViewConfig
        {
            Storage = new StorageOptions
            {
                Root = "unused - the drill supplies its own",
                RetentionDays = 30,
                ContinuousRetentionDays = 14,
                MinFreeGb = 1
            },

            // No Defaults.Continuous, so nothing keeps the substream - the built-in answer since
            // the recording model was settled.
            Cameras =
            {
                new CameraConfig { Id = "cam-25", Host = "h" },
                new CameraConfig { Id = "cam-26", Host = "h" }
            }
        };

        // Ten days of headroom against a thirty-day policy, so the space pass has to take footage
        // that has not expired. That is the half of retention this whole drill exists to watch,
        // and the half a motion-first site meets first.
        var drill = RetentionDrill.Run(config, days: 20, diskGb: 101,
            clipsGbPerCameraDay: 5, continuousGbPerCameraDay: 5);

        try
        {
            Check("a fleet that keeps no substream is modelled as writing none",
                !drill.HasSubstreamTier && drill.Days.All(d => d.ContinuousDays == 0),
                $"{drill.SubstreamCameras} keeping, {drill.Days[^1].ContinuousDays} continuous day(s) held");

            // Not an empty folder either. The sweep enumerates any continuous directory that
            // exists and yields it as a tier folder, so an empty one is still sorted to the front
            // of the space pass, deleted, and frees nothing - a model of a fleet shedding a tier
            // it does not have.
            Check("and writes no continuous folder at all, rather than an empty one",
                !Directory.EnumerateDirectories(drill.Root, OpenTrueViewConfig.ContinuousFolder,
                    SearchOption.AllDirectories).Any());

            // The substream rate is charged per camera that keeps it, so a fleet with none is not
            // billed for a tier it never writes - which is how 96 GB/day became 180.
            Check("and is charged for the clip tier alone",
                Math.Abs(drill.GbPerDay - 10) < 0.001, $"{drill.GbPerDay:0.##} GB/day");

            Check("the space pass still fires", drill.SpacePassFired);

            // The point of the whole check: with nothing expendable to take, it took evidence.
            Check("and what it took was motion clips, because there was nothing else to take",
                drill.Days[^1].ClipDays < config.Storage.RetentionDays,
                $"{drill.Days[^1].ClipDays} clip day(s) against a {config.Storage.RetentionDays}-day policy");
        }
        finally
        {
            try { Directory.Delete(drill.Root, recursive: true); } catch { }
        }
    }


    // ------------------------------------------------------------ two writers at once
    //
    // Every surface that changes a setting does Load, modify, Save. Two of those at once break
    // it in two ways and only one of them is visible: the collision on File.Replace, which at
    // least says so, and the interleave, where both writes succeed, the second wins whole, and
    // the first change is gone while its caller reports what it computed.
    //
    // These are written as a tripwire rather than as a description. Take the lock out of Save
    // and the concurrency check fails; take the stamp check out and the interleave check fails;
    // and they fail separately, because they are guarding different halves.

    /// <summary>A scratch config file with one camera in it, and its path.</summary>
    private static string ScratchSite(string name = "cam-1")
    {
        var path = Path.Combine(Path.GetTempPath(), $"otv-concurrency-{Guid.NewGuid():N}.json");

        var config = new OpenTrueViewConfig();
        config.Cameras.Add(new CameraConfig { Id = name, Host = "192.0.2.1", Name = "" });
        config.Save(path);

        return path;
    }

    private static void Scrap(string path)
    {
        foreach (var f in new[] { path, path + ".lock", path + ".tmp" })
            try { File.Delete(f); } catch { }
    }

    /// <summary>
    /// The lost update, which is the whole reason a retry on the sharing violation is the wrong
    /// repair: a retry would let the second write land, and nothing anywhere would say the first
    /// change had been thrown away.
    /// </summary>
    private static void AnInterleavedSaveIsRefusedRatherThanLosingTheOtherChange()
    {
        var path = ScratchSite();

        try
        {
            // Two readers of the same starting point - two browser tabs, or a browser and a
            // console. Neither knows about the other.
            var first = OpenTrueViewConfig.Load(path);
            var second = OpenTrueViewConfig.Load(path);

            (first with { Storage = first.Storage with { RetentionDays = 7 } }).Save(path);

            var refused = false;
            try
            {
                (second with { Storage = second.Storage with { RetentionDays = 21 } }).Save(path);
            }
            catch (ConfigChangedException)
            {
                refused = true;
            }

            Check("the second of two interleaved saves is refused", refused);

            Check("and the first change is still what is stored",
                OpenTrueViewConfig.Load(path).Storage.RetentionDays == 7,
                $"{OpenTrueViewConfig.Load(path).Storage.RetentionDays} days");

            // Re-reading is the whole remedy, and it has to actually work - a conflict that
            // cannot be recovered from is a site nobody can edit.
            var again = OpenTrueViewConfig.Load(path);
            (again with { Storage = again.Storage with { RetentionDays = 21 } }).Save(path);

            Check("reading it again and repeating the change lands",
                OpenTrueViewConfig.Load(path).Storage.RetentionDays == 21);
        }
        finally { Scrap(path); }
    }

    /// <summary>
    /// A config that was never read from a file has nothing to conflict with, and must write.
    /// This is `config init`, the empty config the add-a-camera path starts from, and every
    /// fixture in this file - so getting it wrong would break a first install rather than a race.
    /// </summary>
    private static void AConfigThatWasNeverLoadedIsWrittenUnconditionally()
    {
        var path = Path.Combine(Path.GetTempPath(), $"otv-fresh-{Guid.NewGuid():N}.json");

        try
        {
            Check("a config with no stamp has nothing to check against", new OpenTrueViewConfig().Stamp is null);

            new OpenTrueViewConfig().Save(path);
            Check("and writes", File.Exists(path));

            // Over the top of a file this instance has never read: still unconditional, because
            // there is no claim being made about what was there.
            var fresh = new OpenTrueViewConfig();
            fresh.Cameras.Add(new CameraConfig { Id = "cam-9", Host = "192.0.2.9" });
            fresh.Save(path);

            Check("including over a file it never read", OpenTrueViewConfig.Load(path).Cameras.Count == 1);
        }
        finally { Scrap(path); }
    }

    /// <summary>
    /// Saving somewhere else is a deliberate thing several commands do - a scratch site under
    /// OPENTRUEVIEW_CONFIG, a backup, the migration script. A stamp taken from one file says
    /// nothing whatever about another, and checking it there would refuse a copy for no reason.
    /// </summary>
    private static void AStampSaysNothingAboutADifferentFile()
    {
        var from = ScratchSite();
        var to = ScratchSite("cam-2");

        try
        {
            var config = OpenTrueViewConfig.Load(from);

            // Something else writes the destination after this was read from somewhere else.
            var other = OpenTrueViewConfig.Load(to);
            (other with { Storage = other.Storage with { RetentionDays = 3 } }).Save(to);

            config.Save(to);

            Check("a config read from one file copies over another without a conflict",
                OpenTrueViewConfig.Load(to).Cameras[0].Id == "cam-1");

            Check("and the stamp is about the file it was read from",
                OpenTrueViewConfig.Load(from).Stamp?.IsAbout(from) == true &&
                OpenTrueViewConfig.Load(from).Stamp?.IsAbout(to) == false);
        }
        finally { Scrap(from); Scrap(to); }
    }

    /// <summary>
    /// `config tune` saves the same instance more than once. A stamp that stayed at what the
    /// instance first read would refuse the second save as a conflict with the first - the guard
    /// firing on the one writer it is certain about.
    /// </summary>
    private static void SavingTheSameConfigTwiceIsNotAConflictWithItself()
    {
        var path = ScratchSite();

        try
        {
            var config = OpenTrueViewConfig.Load(path);
            config.Cameras[0] = config.Cameras[0] with { Name = "FRONT ENTRY" };
            config.Save(path);

            var twice = true;
            try
            {
                config.Cameras[0] = config.Cameras[0] with { Name = "FRONT ENTRY 2" };
                config.Save(path);
            }
            catch (ConfigChangedException) { twice = false; }

            Check("saving one config twice is not a conflict with itself", twice);
            Check("and the second save is what is stored",
                OpenTrueViewConfig.Load(path).Cameras[0].Name == "FRONT ENTRY 2");
        }
        finally { Scrap(path); }
    }

    /// <summary>
    /// The headline. Sixteen writers renaming the same fleet at once, every one of them through
    /// <see cref="ConfigWriter.Update"/> - so every read is inside the lock, nothing conflicts,
    /// and <b>every change lands</b>. The count is what a lost update destroys: it is a
    /// read-modify-write of a value each writer computed from what it read.
    ///
    /// <para>Not a test of the lock's exclusivity so much as of what exclusivity buys. A version
    /// of Update that read outside the lock would still write sixteen times and still never
    /// throw, and would land far fewer than sixteen increments.</para>
    /// </summary>
    private static void EveryConcurrentUpdateLands()
    {
        var path = ScratchSite();

        try
        {
            const int writers = 16;

            var started = OpenTrueViewConfig.Load(path).Storage.RetentionDays;

            var failures = 0;
            var threads = new List<Thread>();

            for (var i = 0; i < writers; i++)
            {
                var thread = new Thread(() =>
                {
                    try
                    {
                        ConfigWriter.Update<bool>(config =>
                        {
                            // Both halves are derived from what was read, which is the shape
                            // every endpoint has and the shape a lost update silently unmakes.
                            var cam = config.Cameras[0];
                            config.Cameras[0] = cam with { Name = cam.Name + "." };

                            return (config with
                            {
                                Storage = config.Storage with
                                {
                                    RetentionDays = config.Storage.RetentionDays + 1
                                }
                            }, true);
                        }, path: path);
                    }
                    catch
                    {
                        Interlocked.Increment(ref failures);
                    }
                });

                threads.Add(thread);
                thread.Start();
            }

            foreach (var t in threads) t.Join();

            var after = OpenTrueViewConfig.Load(path);

            Check($"{writers} concurrent updates all succeed", failures == 0, $"{failures} failed");

            Check("and every one of them is in what was stored",
                after.Storage.RetentionDays == started + writers,
                $"{after.Storage.RetentionDays} against {started + writers}");

            Check("including the part of the record they each rewrote whole",
                after.Cameras[0].Name.Length == writers,
                $"{after.Cameras[0].Name.Length} of {writers}");
        }
        finally { Scrap(path); }
    }

    /// <summary>
    /// A change that refuses - a validation failure, a camera that is not there - must leave the
    /// file exactly as it was. The refusal has to be inside, because it has to be deciding about
    /// the same config that would have been stored.
    /// </summary>
    private static void NothingIsWrittenWhenTheChangeRefuses()
    {
        var path = ScratchSite();

        try
        {
            var before = File.ReadAllText(path);

            var answer = ConfigWriter.Update<string>(
                _ => (null, "refused"), path: path);

            Check("a change that returns nothing writes nothing", File.ReadAllText(path) == before);
            Check("and its answer is still the caller's", answer == "refused");
        }
        finally { Scrap(path); }
    }

    /// <summary>
    /// The audit trail must not describe a save that did not happen. This project has already
    /// paid for that once - the self-test put 120 invented certificate-replaced lines into this
    /// site's own log - so the ordering is enforced by Update rather than left to each caller.
    /// </summary>
    private static void AnAuditEntryCannotBeWrittenForASaveThatDidNotHappen()
    {
        var path = ScratchSite();

        try
        {
            var recorded = 0;

            ConfigWriter.Update<bool>(_ => (null, false), stored: () => recorded++, path: path);
            Check("nothing is recorded for a change that refused", recorded == 0);

            ConfigWriter.Update<bool>(
                config => (config with { Storage = config.Storage with { RetentionDays = 9 } }, true),
                stored: () => recorded++, path: path);

            Check("and exactly one entry for a change that landed", recorded == 1);

            Check("which is recorded after the file says so",
                OpenTrueViewConfig.Load(path).Storage.RetentionDays == 9);
        }
        finally { Scrap(path); }
    }

    /// <summary>
    /// Where the lock lives, and what it must not do.
    ///
    /// <para>Beside the config, so two sites under different OPENTRUEVIEW_CONFIG paths do not
    /// queue behind each other and two processes on one site do. And never on the config itself:
    /// a file held exclusively while it is written is a file nothing else can read, which is the
    /// lesson the soak taught about the recorder holding its own footage open - and here it would
    /// also break File.Replace, which needs the target free.</para>
    /// </summary>
    private static void TheLockIsBesideTheConfigAndNeverBlocksAReader()
    {
        var one = ScratchSite();
        var two = ScratchSite("cam-2");

        try
        {
            Check("the lock is beside the config it guards",
                ConfigWriter.LockPathFor(one) == one + ".lock");

            Check("so two sites do not share one",
                ConfigWriter.LockPathFor(one) != ConfigWriter.LockPathFor(two));

            var readable = false;
            var otherSiteWrote = false;
            var contended = true;

            ConfigWriter.Update<bool>(config =>
            {
                // Everything below happens while this thread holds the lock on `one`.
                readable = OpenTrueViewConfig.Load(one).Cameras.Count == 1;

                // A different config is a different lock, so it is not held up at all.
                var t = new Thread(() =>
                {
                    ConfigWriter.Update<bool>(
                        c => (c with { Storage = c.Storage with { RetentionDays = 5 } }, true),
                        path: two);
                    otherSiteWrote = true;
                });

                t.Start();
                t.Join(TimeSpan.FromSeconds(5));

                // And the same config, asked for from another thread, is genuinely refused
                // rather than handed over - which is the exclusivity the whole thing rests on.
                using (var held = TryTake(one)) contended = held is null;

                return (config, true);
            }, path: one);

            Check("a reader is never blocked by a save", readable);
            Check("another site's writer is not held up either", otherSiteWrote);
            Check("but the same site's lock is genuinely exclusive", contended);
        }
        finally { Scrap(one); Scrap(two); }

        // Taken from another thread on purpose: Acquire is reentrant within a thread, so asking
        // on this one would answer about the handle we are already holding.
        static IDisposable? TryTake(string path)
        {
            IDisposable? got = null;

            var t = new Thread(() =>
            {
                try
                {
                    got = new FileStream(
                        ConfigWriter.LockPathFor(path), FileMode.OpenOrCreate,
                        FileAccess.ReadWrite, FileShare.None);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            });

            t.Start();
            t.Join();
            return got;
        }
    }

    /// <summary>
    /// The POSIX TZ string, which has one trap that would put the whole fleet sixteen hours out
    /// rather than eight: the offset is <b>west-positive</b>, the opposite sign to the UTC offset
    /// everyone else writes. Pacific is PST8, not PST-8.
    /// </summary>
    private static void TheTimeZoneStringIsWestPositive()
    {
        if (FindZone("Pacific Standard Time", "America/Los_Angeles") is not { } pacific)
        {
            Check("Pacific Standard Time is available to test against", false, "zone not installed");
            return;
        }

        var tz = CameraClock.PosixTimeZone(pacific);

        // This is the check that was skipping itself on Linux, and skipping it hid a real fault:
        // the abbreviation table was keyed on Windows zone ids only, so `America/Los_Angeles`
        // fell through to STD/DST and every camera would have been sent STD8DST - correct time,
        // correct rules, wrong letters on the picture.
        Check("Pacific is written the POSIX way round", tz.StartsWith("PST8PDT"), tz);

        Check("with the US transition rules and no redundant summer offset",
            tz == "PST8PDT,M3.2.0/2,M11.1.0/2", tz);

        if (FindZone("W. Europe Standard Time", "Europe/Berlin") is { } berlin)
            Check("and a zone east of Greenwich comes out negative",
                CameraClock.PosixTimeZone(berlin).StartsWith("CET-1CEST"),
                CameraClock.PosixTimeZone(berlin));

        // Whatever this host's own zone is, it must not fall through to the placeholder - that is
        // the shape the Linux fault had, and it is silent because the numbers around it are right.
        var here = CameraClock.PosixTimeZone(TimeZoneInfo.Local);
        Check("this machine's own zone has real letters, not the STD/DST placeholder",
            !here.StartsWith("STD"), $"{TimeZoneInfo.Local.Id} -> {here}");
    }

    /// <summary>
    /// A zone by either spelling. <c>TimeZoneInfo.Local.Id</c> is a Windows id on Windows and an
    /// IANA one on Linux, and <c>InvariantGlobalization</c> - which is what keeps a minimal
    /// container from needing ICU - takes the conversion between them away.
    /// </summary>
    private static TimeZoneInfo? FindZone(params string[] ids)
    {
        foreach (var id in ids)
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { /* try the next */ }
        }

        return null;
    }

    /// <summary>
    /// Comparing zones by what they mean rather than by how they read.
    ///
    /// Every camera on this fleet re-renders what it is given: send <c>PST8PDT,M3.2.0/2,
    /// M11.1.0/2</c> to a Hikvision and read back <c>PST+8:00:00PDT07:00:00,M3.2.0/02:00:00,
    /// M11.1.0/02:00:00</c>. Compared as text that is a camera that ignored the write, and the
    /// tool would report four cameras as accepted-but-ignored for ever while re-pushing a setting
    /// that was never wrong - which is precisely the noise that hides a real ignored write.
    /// </summary>
    private static void ZonesAreComparedByMeaningNotBySpelling()
    {
        const string ours = "PST8PDT,M3.2.0/2,M11.1.0/2";

        Check("a camera's spelled-out rendering is the same zone",
            CameraClock.SameZone(ours, "PST+8:00:00PDT07:00:00,M3.2.0/02:00:00,M11.1.0/02:00:00"));

        Check("and so is one that leaves the summer offset implied",
            CameraClock.SameZone("PST+8:00:00PDT07:00:00,M3.2.0/2,M11.1.0/2", ours));

        // The whole reason this cannot be a loose comparison: a sign error is eight hours of
        // wrong timestamps and the strings differ by one character.
        Check("the sign is not negotiable",
            !CameraClock.SameZone(ours, "PST-8:00:00PDT-7:00:00,M3.2.0/02:00:00,M11.1.0/02:00:00"));

        Check("nor is the factory zone this fleet shipped with",
            !CameraClock.SameZone(ours, "CST-8"));

        Check("nor are different transition dates",
            !CameraClock.SameZone(ours, "PST8PDT,M3.2.0/2,M10.5.0/2"));

        Check("an unset zone matches only another unset one",
            CameraClock.SameZone(null, null) && !CameraClock.SameZone(null, ours));
    }

    /// <summary>
    /// Five seconds is not a precision target - it is the point past which two cameras watching
    /// one incident stop lining up. The survey that motivated all of this found `.21` and `.22`
    /// 93 minutes apart.
    /// </summary>
    private static void DriftIsJudgedAgainstWhatReviewNeeds()
    {
        ClockReading At(TimeSpan drift) => new(DateTimeOffset.UtcNow, drift, "NTP", "PST8PDT", false, null);

        Check("a second out is in step", At(TimeSpan.FromSeconds(1)).Aligned);
        Check("a minute out is not", !At(TimeSpan.FromMinutes(1)).Aligned);
        Check("and neither is a minute out the other way", !At(TimeSpan.FromMinutes(-1)).Aligned);

        Check("a camera that never answered is never called aligned",
            !ClockReading.Unknown.Aligned && !ClockReading.Unknown.Reachable);

        Check("years out reads as years, not as seconds",
            At(TimeSpan.FromDays(-3130)).DriftText == "-3130 days",
            At(TimeSpan.FromDays(-3130)).DriftText);
    }

    /// <summary>
    /// The two files that hold something worth stealing must end up readable by their owner and
    /// nobody else - on whatever this is running on. Until 2026-08-21 the answer off Windows was
    /// "no protection at all, and no warning either".
    /// </summary>
    private static void ASecretFileIsRestrictedOnEveryPlatform()
    {
        var path = Path.Combine(Path.GetTempPath(), "opentrueview-secret-" + Guid.NewGuid().ToString("N"));

        try
        {
            File.WriteAllText(path, "a password verifier");

            Check("a secret file can be restricted here", SecureFile.Harden(path));

            // The question and the setting live together on purpose: a check that asked the
            // filesystem one way while something else set it another is how the two drift.
            Check("and afterwards nothing but its owner can read it",
                SecureFile.ReadableByOthers(path) is false,
                $"{SecureFile.ReadableByOthers(path)}");

            if (!OperatingSystem.IsWindows())
                Check("which on Unix means mode 0600",
                    File.GetUnixFileMode(path) == (UnixFileMode.UserRead | UnixFileMode.UserWrite),
                    $"{File.GetUnixFileMode(path)}");

            // Never an exception, and never a claim it worked. Callers report the false and carry
            // on, because stopping the recorder over a permissions failure would be worse.
            Check("a file that is not there cannot be hardened, and says so rather than throwing",
                !SecureFile.Harden(Path.Combine(path, "no", "such", "file")));

            Check("and its readability is unknown rather than false",
                SecureFile.ReadableByOthers(path + "-absent") is null);
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }

    /// <summary>
    /// Where an install puts its config and its footage, checked on whatever this is running on.
    ///
    /// These are two constants and they are two on purpose. Off Windows the obvious answers are
    /// both wrong in ways that only appear after deployment: <c>CommonApplicationData</c> is
    /// <c>/usr/share</c>, which a service user cannot write, and the footage root was
    /// <c>./clips</c>, which for a systemd unit is wherever the manager happened to start it.
    /// Neither fails at build time and neither fails on the developer's machine.
    /// </summary>
    private static void TheInstalledPathsAreWritableAndSeparate()
    {
        var config = OpenTrueViewConfig.InstalledPath;
        var footage = new StorageOptions().Root;

        // A relative default is a different directory per invocation, which for the footage root
        // means retention sweeping a tree nobody meant to create.
        Check("the installed config path is absolute", Path.IsPathFullyQualified(config), config);
        Check("and so is the default footage root", Path.IsPathFullyQualified(footage), footage);

        // /usr/share is root-only, so an install there cannot write its own camera list.
        if (!OperatingSystem.IsWindows())
        {
            Check("off Windows the config is not under /usr",
                !config.StartsWith("/usr/", StringComparison.Ordinal), config);

            Check("and the footage root is not either",
                !footage.StartsWith("/usr/", StringComparison.Ordinal), footage);
        }

        // Several terabytes of video does not belong in a configuration directory - and the
        // reason these are separate constants rather than one root with two subfolders.
        var configDir = Path.GetDirectoryName(config)!;
        Check("footage does not land inside the config directory",
            !footage.StartsWith(configDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(footage.TrimEnd(Path.DirectorySeparatorChar),
                              configDir.TrimEnd(Path.DirectorySeparatorChar),
                              StringComparison.OrdinalIgnoreCase),
            $"{footage} vs {configDir}");

        // Everything else this site keeps is defined as "beside the config", which is what lets
        // OPENTRUEVIEW_CONFIG aim a whole scratch site. A second platform rule anywhere breaks it.
        var scratch = Path.Combine(Path.GetTempPath(), "opentrueview-paths-" + Guid.NewGuid().ToString("N"));
        var previous = Environment.GetEnvironmentVariable("OPENTRUEVIEW_CONFIG");

        try
        {
            Environment.SetEnvironmentVariable("OPENTRUEVIEW_CONFIG", Path.Combine(scratch, "opentrueview.json"));

            Check("accounts follow the config wherever it is pointed",
                Path.GetDirectoryName(Users.ResolvePath()) == scratch, Users.ResolvePath());
            Check("so does the event log",
                Path.GetDirectoryName(EventLog.ResolvePath()) == scratch, EventLog.ResolvePath());
            Check("so does the clock history",
                Path.GetDirectoryName(ClockHistory.ResolvePath()) == scratch, ClockHistory.ResolvePath());
            Check("so does the decode verdict",
                Path.GetDirectoryName(DecodeBench.ResolvePath()) == scratch, DecodeBench.ResolvePath());
            Check("so does the web certificate",
                Path.GetDirectoryName(WebCertificate.ResolvePath()) == scratch, WebCertificate.ResolvePath());
        }
        finally
        {
            Environment.SetEnvironmentVariable("OPENTRUEVIEW_CONFIG", previous);
        }
    }

    /// <summary>
    /// The SDP carries more than the video track, and the audio backlog item turns on what is
    /// actually in it. Driven from a real body off this fleet rather than a made-up one.
    /// </summary>
    private static void TheSdpCarriesMoreThanTheVideoTrack()
    {
        // cam-23's own SDP, trimmed. Note the audio line: static payload type 0, which RFC 3551
        // defines as PCMU at 8000 Hz - and a rtpmap declaring 16000. The camera wins.
        var body = """
            v=0
            o=- 2208988800 2208988800 IN IP4 192.168.20.23
            s=Media Presentation
            c=IN IP4 0.0.0.0
            t=0 0
            m=video 0 RTP/AVP 98
            a=control:trackID=0
            a=rtpmap:98 H265/90000
            m=audio 0 RTP/AVP 0
            a=control:trackID=1
            a=rtpmap:0 PCMU/16000
            m=application 0 RTP/AVP 107
            a=control:trackID=4
            a=rtpmap:107 vnd.onvif.metadata/90000
            """;

        var media = Sdp.Parse(body);

        Check("every media section is parsed, not only the video one",
            media.Count == 3, $"{media.Count} section(s)");

        var audio = media.FirstOrDefault(m => m.Kind == "audio");

        Check("the audio track is found with its control URL",
            audio is { Codec: "PCMU", Control: "trackID=1" });

        // The trap, and it is the same shape as Media1 reporting an H.265 encoder as H264: a
        // static mapping the camera contradicts. Anything taking 8000 Hz from payload type 0
        // would write this camera's audio at half speed and nothing would complain.
        Check("a clock rate is read from the camera's rtpmap, not from the payload type's definition",
            audio is { PayloadType: 0, ClockRate: 16000 }, $"{audio?.ClockRate} Hz");

        Check("and the metadata track is neither video nor audio",
            media.Any(m => m.Kind == "application" && m.Codec == "vnd.onvif.metadata"));

        Check("a stream with only video parses to one section",
            Sdp.Parse("m=video 0 RTP/AVP 96\na=rtpmap:96 H264/90000\n") is { Count: 1 });
    }

    /// <summary>
    /// What cut the clips, summarised off the sidecars. The two ways this could quietly lie are a
    /// denominator that assumes the recorder ran all day, and an unknown folded into a known.
    /// </summary>
    private static void WhatCutTheClipsIsNotWhatTriggeredThem()
    {
        Check("an unrecognised topic still came from the camera",
            TriggerStats.Classify("VideoSource/MotionAlarm") == TriggerSource.Camera);

        Check("our own differencer is named",
            TriggerStats.Classify("pixel") == TriggerSource.Pixel);

        // Not folded into either side. Every clip written before the sidecar existed is in this
        // state, and a total that absorbs the unknown describes a fleet from part of its data.
        Check("a clip with no sidecar is neither, and says so",
            TriggerStats.Classify(null) == TriggerSource.Unrecorded
            && TriggerStats.Classify("") == TriggerSource.Unrecorded);

        var day = new DateTimeOffset(2026, 8, 20, 0, 0, 0, TimeSpan.Zero);

        ClipEntry C(string camera, double hour, string? trigger, double seconds = 60) => new()
        {
            Camera = camera, Started = day.AddHours(hour), Seconds = seconds, Bytes = 1_000_000,
            Trigger = trigger
        };

        var config = new OpenTrueViewConfig
        {
            Cameras =
            [
                new CameraConfig { Id = "cam-22", Name = "hik", Host = "192.168.20.22" },
                new CameraConfig { Id = "cam-32", Name = "reo", Host = "192.168.20.32" }
            ]
        };

        // The shape the live archive actually produced on cam-22: four clips from the camera's own
        // detector and the rest from the observer the audit promoted.
        var clips = new List<ClipEntry>
        {
            C("cam-22", 0, "RuleEngine/CellMotionDetector/Motion"),
            C("cam-22", 1, "pixel"), C("cam-22", 2, "pixel"), C("cam-22", 3, "pixel"),
            C("cam-22", 4, null),
            C("cam-32", 1, "pixel")
        };

        var rows = TriggerStats.Summarise(config, clips);
        var hik = rows.First(r => r.Camera == "cam-22");

        Check("the split between the camera's detector and ours is reported, not merged",
            hik is { Clips: 5, ByCamera: 1, ByPixel: 3, Unrecorded: 1 },
            $"{hik.ByCamera}/{hik.ByPixel}/{hik.Unrecorded} of {hik.Clips}");

        Check("and the share our detector cut is of what is known, not of everything",
            Math.Abs(hik.PixelShare - 0.75) < 0.001, $"{hik.PixelShare:P0}");

        // The denominator. StorageUsage got this wrong once by dividing today's footage by the
        // hours since midnight, which understated this site's write rate three times over - so
        // the span is measured from the clips themselves and assumes nothing about when the
        // recorder started.
        Check("clips per hour is measured over the clips' own extent",
            Math.Abs(hik.SpanHours - (4 + 60 / 3600.0)) < 0.01, $"{hik.SpanHours:0.00} h");

        Check("a single clip cannot divide by zero and report an infinite rate",
            TriggerStats.SpanHoursOf([C("cam-32", 3, "pixel", 1)]) >= 0.1);

        Check("a camera with no clips is absent rather than a row of zeroes",
            rows.Count == 2 && rows.All(r => r.Clips > 0));

        var hours = TriggerStats.ByHour(clips);

        Check("the hour-by-hour shape is the local hour a clip started in",
            hours.Sum() == clips.Count && hours[clips[0].Started.LocalDateTime.Hour] > 0);
    }

    /// <summary>
    /// The decode benchmark's one job is not being fooled by a method that returns quickly because
    /// it did nothing. On this host three of five did exactly that, and the fastest number on the
    /// table belonged to one of them.
    /// </summary>
    private static void AFastAnswerThatIsNotAPictureIsNotAnAnswer()
    {
        // Byte aligned. A nibble-unaligned search over the same buffer's hex finds ffd8ff inside
        // ordinary picture data - which is how a shell version of this counted 50 frames out of a
        // 48-frame run. 0x0F 0xFD 0x8F 0xF0 spells "ffd8ff" in hex and contains no marker.
        Check("a JPEG marker is counted byte aligned, not nibble aligned",
            DecodeBench.CountJpegs([0x0F, 0xFD, 0x8F, 0xF0]) == 0);

        Check("two runs of frames count as two",
            DecodeBench.CountJpegs([0xFF, 0xD8, 0xFF, 0x11, 0x22, 0xFF, 0xD8, 0xFF, 0x33]) == 2);

        Check("and an empty answer counts as none", DecodeBench.CountJpegs([]) == 0);

        DecodeTiming T(string name, int ms, int frames) => new()
        {
            Method = name, Ms = ms, Frames = frames, Wanted = 12,
            Disqualified = frames == 12 ? null : $"produced {frames} of 12 frames"
        };

        // The shape this host actually produced: software honest at 373 ms, and cuda "winning" at
        // 119 ms because it could not load its runtime.
        var verdict = new DecodeVerdict
        {
            Use = DecodeMethod.Software.Name,
            Timings = [T("software", 373, 12), T("cuda", 119, 0), T("qsv", 313, 0)]
        };

        Check("a method that produced nothing is not usable however fast it was",
            verdict.Timings.Where(t => t.Ms < 373).All(t => !t.Usable));

        Check("and software wins when it is the only one that produced a picture",
            verdict.Best?.Method == DecodeMethod.Software.Name && verdict.Saving == 0);

        // The margin. A win inside the noise buys a second decode path that can stop working when
        // a driver is updated, on a machine nobody is watching.
        var marginal = new DecodeVerdict
        {
            Use = "qsv", Timings = [T("software", 100, 12), T("qsv", 90, 12)]
        };

        Check("a 10% win is below the bar for taking on a second decode path",
            marginal.Saving < DecodeBench.WorthIt, $"{marginal.Saving:P0}");

        var clear = new DecodeVerdict { Use = "qsv", Timings = [T("software", 100, 12), T("qsv", 50, 12)] };

        Check("a 50% one is not", clear.Saving >= DecodeBench.WorthIt, $"{clear.Saving:P0}");

        // An unmeasured host must get software, never a guess - it is the only method that cannot
        // be several times slower, and on the substream tier a hardware one measured 5x worse.
        var nowhere = Path.Combine(Path.GetTempPath(), "opentrueview-nodecode-" + Guid.NewGuid().ToString("N") + ".json");

        Check("an unmeasured host decodes in software",
            DecodeBench.Chosen(nowhere).IsSoftware && DecodeBench.Pinned(nowhere) is null);

        // A hardware chain has to scale on the GPU and bring the frames back itself: handing a
        // hardware surface to the software scaler does not fall back, it fails.
        var qsv = DecodeMethod.For("qsv");

        Check("a method known to need its own chain gets it",
            qsv.ChainFor(6, 960).Contains("hwdownload"), qsv.ChainFor(6, 960));

        Check("and derives its own height, or a 4:3 camera comes out stretched",
            qsv.ChainFor(6, 960).Contains("h=-1"));

        // The list is not one somebody chose. It was, of five, and the four being skipped included
        // vaapi - which cannot run on Windows at all and announces that in 44 ms, the fastest
        // number in the whole survey. A method this build has never heard of is still resolvable,
        // so a verdict pinned by another build still produces the right command line.
        var unheardOf = DecodeMethod.For("something-new");

        Check("a method nothing is known about is still tried, with the plain chain",
            unheardOf is { Input: "-hwaccel something-new" }
            && unheardOf.ChainFor(6, 960) == DecodeMethod.For("d3d11va").ChainFor(6, 960));

        Check("and an absent verdict still resolves to software rather than to nothing",
            DecodeMethod.For(null).IsSoftware && DecodeMethod.For("").IsSoftware);
    }

    /// <summary>
    /// A reading is about the instant it was taken; footage outlives it. The whole of this is the
    /// difference between placing a clip against the clock the camera had <i>then</i> and placing
    /// it against the one it has now, and on this fleet that difference has been twenty-one years.
    /// </summary>
    private static void AClockIsPlacedAgainstTheReadingsAroundIt()
    {
        var day = new DateTimeOffset(2026, 8, 19, 0, 0, 0, TimeSpan.Zero);

        ClockSample S(double hours, double driftSeconds, double? face = null) => new()
        {
            At = day.AddHours(hours), Camera = "cam-23", Drift = driftSeconds, Face = face, Mode = "Manual"
        };

        // The shape of the real thing: years out all through the 19th, corrected on the 20th.
        var wrong = TimeSpan.FromDays(-7200).TotalSeconds;
        var history = new List<ClockSample> { S(2, wrong), S(14, wrong), S(30, wrong), S(31, -1) };

        var duringTheSoak = ClockHistory.EstimateAt(history, day.AddHours(22));

        Check("footage from before a correction is placed on the clock the camera had then",
            duringTheSoak.Drift is { } d && Math.Abs(d.TotalDays + 7200) < 1,
            duringTheSoak.Drift?.TotalDays.ToString("0"));

        Check("and the correction itself is never averaged across",
            ClockHistory.EstimateAt(history, day.AddHours(36)).Drift is { TotalSeconds: -1 });

        // Between the last wrong reading and the first right one there is no recorded answer, and
        // saying "7,200 days" there with confidence would be the one lie this feature must not
        // tell. The nearest reading is still offered - it is the best available - but labelled.
        var acrossTheStep = ClockHistory.EstimateAt(history, day.AddHours(30.5));

        Check("a moment inside a correction is flagged rather than answered confidently",
            acrossTheStep.Corrected && acrossTheStep.Known);

        Check("and a moment nowhere near one is not",
            !duringTheSoak.Corrected && !ClockHistory.EstimateAt(history, day.AddHours(36)).Corrected);

        Check("a camera with no readings says so instead of claiming agreement",
            !ClockHistory.EstimateAt([], day).Known);

        // Before every reading, not between two of them. The nearest is the only honest answer and
        // the gap is what says how much it is worth.
        var beforeAnything = ClockHistory.EstimateAt(history, day.AddHours(-48));

        Check("a moment older than every reading takes the oldest, and says how far off it is",
            beforeAnything.Drift is { } b && Math.Abs(b.TotalDays + 7200) < 1
                && beforeAnything.Gap.TotalHours > 49,
            $"gap {beforeAnything.Gap.TotalHours:0} h");

        // The face is what is burnt into the picture and the drift is what lines two cameras up.
        // A camera whose UTC is right and whose zone is wrong has to report the hour, or the
        // readout declares it in step an hour away from the overlay beside it.
        var zoneWrong = new List<ClockSample> { S(10, 0.4, face: -3600) };
        var faced = ClockHistory.EstimateAt(zoneWrong, day.AddHours(10));

        Check("the camera's face is reported separately from its UTC",
            faced.Face is { TotalHours: -1 } && faced.Drift is { TotalSeconds: < 1 },
            $"face {faced.Face?.TotalHours:0.0} h, drift {faced.Drift?.TotalSeconds:0.0} s");
    }

    /// <summary>
    /// The history is written by whatever happens to read a clock - and on this site that is the
    /// health page, on every load. Without coalescing it would be fourteen identical lines a
    /// minute; with the wrong coalescing it would miss the one entry that matters.
    /// </summary>
    private static void AnUnchangedClockIsNotWrittenDownTwice()
    {
        var path = Path.Combine(Path.GetTempPath(), "opentrueview-clocks-" + Guid.NewGuid().ToString("N") + ".jsonl");

        try
        {
            ClockReading Reading(TimeSpan drift, TimeSpan? face = null) =>
                new(DateTimeOffset.UtcNow.Add(drift), drift, "NTP", "PST8PDT", false, null)
                {
                    CameraLocal = face is { } f ? DateTimeOffset.Now.Add(f) : null
                };

            var first = ClockHistory.Record("cam-22", Reading(TimeSpan.FromSeconds(1)), path);
            var repeat = ClockHistory.Record("cam-22", Reading(TimeSpan.FromSeconds(2)), path);

            Check("the first reading of a camera is always kept", first is not null);
            Check("a clock that has not moved is not written down again", repeat is null);

            // The step is the entire point of the file, so it goes in whatever the interval. A
            // correction recorded an hour late is an hour of footage placed on the wrong side of it.
            var moved = ClockHistory.Record("cam-22", Reading(TimeSpan.FromDays(-7200)), path);

            Check("a clock that has moved is written immediately, not on the next hour",
                moved is not null);

            // A zone change moves the overlay without moving UTC by a millisecond - which is
            // exactly what November will do to most of this fleet.
            var zoned = ClockHistory.Record("cam-22",
                Reading(TimeSpan.FromDays(-7200), face: TimeSpan.FromHours(-1)), path);

            Check("and so is a clock whose face moved while its UTC did not", zoned is not null);

            Check("a camera that would not say has nothing recorded about it",
                ClockHistory.Record("cam-22", ClockReading.Unknown, path) is null);

            var read = ClockHistory.Read("cam-22", path: path);

            Check("what was written reads back, oldest first",
                read.Count == 3 && read[0].At <= read[1].At && read[1].At <= read[2].At,
                $"{read.Count} samples");

            Check("and another camera's readings are not in it",
                ClockHistory.Read("cam-31", path: path).Count == 0);

            // Same rule as the event log: a history that cannot be written must not be able to
            // break the health check that was writing it.
            Check("an unwritable history refuses quietly rather than throwing",
                ClockHistory.Record("cam-22", Reading(TimeSpan.Zero), Path.GetTempPath()) is null);
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }


    /// <summary>
    /// A legal hold has to beat the calendar. The clip's companions go with it - a clip whose
    /// sidecar and thumbnail were swept away is an evidence file nobody can find - and everything
    /// else in that day folder still goes, because a hold protects footage rather than freezing a
    /// whole day of the archive.
    /// </summary>
    private static void ALegalHoldOutlivesTheRetentionPolicy()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            var config = new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = root, RetentionDays = 30, MinFreeGb = 0 },
                Cameras = { new CameraConfig { Id = "cam-22", Host = "192.168.20.22" } }
            };

            var day = Path.Combine(root, "cam-22", DateTime.Today.AddDays(-90).ToString("yyyy-MM-dd"));
            Directory.CreateDirectory(day);

            var held = Path.Combine(day, "evidence.mp4");
            var ordinary = Path.Combine(day, "ordinary.mp4");

            foreach (var file in new[] { held, ordinary })
            {
                File.WriteAllBytes(file, new byte[1024]);
                File.WriteAllText(file + ".json", "{}");
                File.WriteAllBytes(file + ".jpg", new byte[64]);
            }

            Holds.Place(held, "claim 2026-114");

            Retention.Sweep(config);

            Check("footage on legal hold survives its own expiry", File.Exists(held));

            Check("and so do its index entry and its thumbnail",
                File.Exists(held + ".json") && File.Exists(held + ".jpg"));

            Check("the day folder is kept rather than deleted whole", Directory.Exists(day));

            Check("but everything else in it still expires",
                !File.Exists(ordinary) && !File.Exists(ordinary + ".json") && !File.Exists(ordinary + ".jpg"));

            // Releasing has to actually release, or a hold placed by mistake is permanent.
            Check("the hold can be released", Holds.Release(held));

            Retention.Sweep(config);

            Check("and then the day expires like any other", !Directory.Exists(day));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// The half that actually matters on this site. Age expiry is the easy case; the space pass
    /// deletes footage that has <i>not</i> expired, and per <c>retention --drill</c> it is the
    /// policy in force here from day 15 onwards. A hold that only survived the calendar would
    /// protect nothing at all.
    /// </summary>
    private static void ALegalHoldAlsoBeatsTheSpacePass()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            var config = new OpenTrueViewConfig
            {
                // Nothing here is near expiry: anything deleted was deleted for space.
                Storage = new StorageOptions
                {
                    Root = root, RetentionDays = 30, ContinuousRetentionDays = 14, MinFreeGb = 20
                },
                Cameras = { new CameraConfig { Id = "cam-22", Host = "192.168.20.22" } }
            };

            string Day(int daysAgo) =>
                Path.Combine(root, "cam-22", DateTime.Today.AddDays(-daysAgo).ToString("yyyy-MM-dd"));

            foreach (var daysAgo in new[] { 1, 2, 3 })
            {
                Directory.CreateDirectory(Day(daysAgo));
                File.WriteAllBytes(Path.Combine(Day(daysAgo), "clip.mp4"), new byte[10]);
            }

            // The oldest day is the one the space pass would take first, so hold that one.
            var protectedClip = Path.Combine(Day(3), "clip.mp4");
            Holds.Place(protectedClip, "claim 2026-114");

            const long Gb = 1024L * 1024 * 1024;
            var env = new SweepEnvironment(
                () => DateTime.Today,
                (_, notionallyFreed) =>
                    (32 - (RetentionDrill.DirectoryBytes(root) - notionallyFreed)) * Gb);

            var result = Retention.Sweep(config, dryRun: false, env);

            Check("the space pass skips past held footage to take the next-oldest day",
                File.Exists(protectedClip) && !Directory.Exists(Day(2)));

            Check("and says the hold is why that folder is still there",
                result.Notes.Any(n => n.Contains("legal hold")),
                string.Join(" | ", result.Notes));

            // The dangerous failure is not deleting the wrong thing, it is never finishing: a
            // folder that frees no bytes must not be counted as progress or picked twice.
            Check("a folder that frees nothing does not stall the sweep", Directory.Exists(Day(3)));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// A hold on the substream tier, which is the one retention treats as expendable. The safety
    /// net is exactly where an incident lives when no detector fired on it, so it has to be
    /// holdable too - and the continuous folder is swept on its own shorter clock and deleted
    /// first under space pressure, so it is the easiest place to lose something.
    /// </summary>
    private static void AHoldWorksOnTheSubstreamTierToo()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            var config = new OpenTrueViewConfig
            {
                Storage = new StorageOptions
                {
                    Root = root, RetentionDays = 30, ContinuousRetentionDays = 7, MinFreeGb = 0
                },
                Cameras = { new CameraConfig { Id = "cam-22", Host = "192.168.20.22" } }
            };

            var day = Path.Combine(root, "cam-22", DateTime.Today.AddDays(-20).ToString("yyyy-MM-dd"));
            var continuous = Path.Combine(day, OpenTrueViewConfig.ContinuousFolder);
            Directory.CreateDirectory(continuous);

            var kept = Path.Combine(continuous, "cont-kept.mp4");
            var swept = Path.Combine(continuous, "cont-swept.mp4");

            File.WriteAllBytes(kept, new byte[2048]);
            File.WriteAllBytes(swept, new byte[2048]);
            File.WriteAllBytes(Path.Combine(day, "clip.mp4"), new byte[1024]);

            Holds.Place(kept, "the incident nothing triggered on");

            Retention.Sweep(config);

            Check("a held segment survives the substream cutoff", File.Exists(kept));
            Check("the rest of that day's substream footage still goes", !File.Exists(swept));
            Check("and the clips from the same day are untouched",
                File.Exists(Path.Combine(day, "clip.mp4")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// Holding is idempotent and a broken marker still protects. Both matter for the same reason:
    /// the failure mode of a legal hold is footage disappearing, so every ambiguous case has to
    /// resolve towards keeping it.
    /// </summary>
    private static void AHoldFailsTowardsKeepingTheFootage()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(root);
            var clip = Path.Combine(root, "evidence.mp4");
            File.WriteAllBytes(clip, new byte[16]);

            var first = Holds.Place(clip, "claim 2026-114");
            var second = Holds.Place(clip, "someone else looking at it later");

            Check("re-holding keeps the original note rather than overwriting it",
                second.Reason == first.Reason && second.Placed == first.Placed, second.Reason);

            File.WriteAllText(Holds.MarkerFor(clip), "this is not json");

            Check("a marker that will not parse still means do not delete",
                Holds.IsHeld(clip) && Holds.ProtectedPathsUnder(root).Count == 1);

            Check("and it is reported rather than silently dropped",
                Holds.Read(Holds.MarkerFor(clip))?.Reason?.Contains("unreadable") == true);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    // ------------------------------------------------------------------ accounts

    private static UserAccount Account(string name, string password, UserRole role) =>
        Users.Create(name, password, role);

    /// <summary>
    /// The ordinary path, and the one property that makes the roles worth having: they compare.
    /// Every check in the web app reads <c>role &gt;= Operator</c> rather than listing the roles
    /// that qualify, which is what stops a fourth role meaning a visit to every endpoint.
    /// </summary>
    private static void APasswordVerifiesAndRolesCompare()
    {
        var users = new Users().With(Account("val", "a-viewers-passphrase", UserRole.Viewer));

        Check("the right password is accepted", users.Verify("val", "a-viewers-passphrase").Succeeded);
        Check("a wrong one is not", !users.Verify("val", "a-viewers-passphras").Succeeded);
        Check("and the username is not case sensitive", users.Verify("VAL", "a-viewers-passphrase").Succeeded);

        Check("an operator outranks a viewer", UserRole.Operator > UserRole.Viewer);
        Check("and an admin outranks both", UserRole.Admin > UserRole.Operator);
    }

    /// <summary>
    /// A bad username and a bad password have to be indistinguishable from outside, or the sign-in
    /// page is a way to find out who has an account on a system whose whole subject is a property.
    /// </summary>
    private static void ABadNameLooksExactlyLikeABadPassword()
    {
        var users = new Users().With(Account("val", "a-viewers-passphrase", UserRole.Viewer));

        var noSuchUser = users.Verify("nobody", "a-viewers-passphrase");
        var wrongPassword = users.Verify("val", "something-else-entirely");

        Check("the two failures are the same message",
            noSuchUser.Message == wrongPassword.Message, noSuchUser.Message);

        Check("and neither of them says which it was",
            !noSuchUser.Message.Contains("user", StringComparison.OrdinalIgnoreCase) ||
            noSuchUser.Message == wrongPassword.Message);

        // The timing has to match too, which is why the unknown-name path burns a hash rather than
        // returning early. Measured rather than asserted exactly - a CI machine's scheduler is not
        // going to give a tight bound - but an early return is ~600,000 iterations faster, which is
        // an order of magnitude and shows up even in a noisy sample.
        var absent = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 3; i++) users.Verify("nobody", "a-viewers-passphrase");
        absent.Stop();

        var present = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 3; i++) users.Verify("val", "something-else-entirely");
        present.Stop();

        var ratio = absent.Elapsed.TotalMilliseconds / Math.Max(0.001, present.Elapsed.TotalMilliseconds);

        Check("an unknown username costs the same work as a known one",
            ratio is > 0.4 and < 2.5, $"{ratio:0.00}x");
    }

    /// <summary>
    /// The stamp means "this session is revoked" and nothing else. Getting that wrong in either
    /// direction is expensive: too eager and promoting a colleague throws them out of what they
    /// were doing, too lax and a suspended account keeps working until its cookie expires.
    /// </summary>
    private static void TheStampRevokesSessionsAndARoleChangeDoesNot()
    {
        var account = Account("opal", "an-operators-passphrase", UserRole.Operator);

        Check("changing the password revokes every open session",
            Users.WithPassword(account, "a-new-passphrase").Stamp != account.Stamp);

        Check("suspending the account does too",
            Users.WithDisabled(account, true).Stamp != account.Stamp);

        Check("but a role change does not sign anybody out",
            Users.WithRole(account, UserRole.Admin).Stamp == account.Stamp);

        Check("and it really did change the role",
            Users.WithRole(account, UserRole.Admin).Role == UserRole.Admin);

        Check("setting the role it already has changes nothing at all",
            Users.WithRole(account, UserRole.Operator) == account);
    }

    /// <summary>
    /// The cost of hashing is stored per account so it can be raised later. That is only worth
    /// anything if an account hashed at the old cost still works and is quietly brought forward.
    /// </summary>
    private static void AnOldHashStillWorksAndIsUpgradedOnUse()
    {
        // What an account created before the cost was raised looks like.
        var old = Users.Create("val", "a-viewers-passphrase", UserRole.Viewer) with { Iterations = 0 };
        old = Users.WithPassword(old, "a-viewers-passphrase") with { Iterations = 1000 };

        // Re-derived at the stored cost, so the stored hash and the stored count have to agree.
        var salt = Convert.FromBase64String(old.Salt);
        old = old with
        {
            Hash = Convert.ToBase64String(System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(
                "a-viewers-passphrase", salt, 1000, System.Security.Cryptography.HashAlgorithmName.SHA256, 32))
        };

        var users = new Users().With(old);
        var result = users.Verify("val", "a-viewers-passphrase");

        Check("a password hashed at an older cost still signs in", result.Succeeded);

        var after = users.SignedIn(result.User!, "a-viewers-passphrase").Find("val")!;

        Check("and is re-hashed at the current cost", after.Iterations == Users.DefaultIterations,
            $"{old.Iterations} -> {after.Iterations}");

        Check("without signing them out of the session they just opened",
            after.Stamp == old.Stamp);

        Check("the upgraded hash verifies",
            new Users().With(after).Verify("val", "a-viewers-passphrase").Succeeded);

        Check("and the old password is still the only one that works",
            !new Users().With(after).Verify("val", "some-other-passphrase").Succeeded);
    }

    /// <summary>
    /// Guessing has to get slower, and a colleague's guessing must not lock the owner out for good.
    /// The clock is injected so an hour of lockout runs in a millisecond.
    /// </summary>
    private static void GuessingGetsSlowerAndSuccessClearsIt()
    {
        var now = new DateTimeOffset(2026, 8, 20, 12, 0, 0, TimeSpan.Zero);
        var throttle = new SignInThrottle(() => now);
        var users = new Users().With(Account("opal", "an-operators-passphrase", UserRole.Operator));

        for (var i = 0; i < SignInThrottle.Grace; i++)
            users.Verify("opal", "wrong", throttle);

        Check("a few typos cost nothing", throttle.Blocked("opal") is null);

        users.Verify("opal", "wrong", throttle);
        var first = throttle.Blocked("opal");

        Check("the next one starts a delay", first is not null, $"{first?.TotalSeconds:0}s");

        Check("and the right password is refused while it lasts",
            users.Verify("opal", "an-operators-passphrase", throttle).Outcome == SignInOutcome.Throttled);

        // Wait it out, guess wrong again, and the next delay must be longer than the last.
        now += first!.Value + TimeSpan.FromSeconds(1);
        users.Verify("opal", "wrong", throttle);
        var second = throttle.Blocked("opal");

        Check("each further guess waits longer than the one before",
            second > first, $"{first?.TotalSeconds:0}s -> {second?.TotalSeconds:0}s");

        Check("the delay is capped, so this is not a way to lock somebody out for a day",
            second <= SignInThrottle.Ceiling);

        Check("another account is unaffected by all of it", throttle.Blocked("val") is null);

        now += second!.Value + TimeSpan.FromSeconds(1);
        Check("the right password eventually gets through",
            users.Verify("opal", "an-operators-passphrase", throttle).Succeeded);

        Check("and clears the count, so the owner is not held to a stranger's guessing",
            throttle.Blocked("opal") is null);
    }

    /// <summary>
    /// A suspended account must fail even with the correct password - and must not be told apart
    /// from a wrong one until the password has been proved.
    /// </summary>
    private static void ASuspendedAccountCannotSignIn()
    {
        var account = Users.WithDisabled(Account("val", "a-viewers-passphrase", UserRole.Viewer), true);
        var users = new Users().With(account);

        var right = users.Verify("val", "a-viewers-passphrase");
        var wrong = users.Verify("val", "not-the-passphrase");

        Check("the right password still does not get in", !right.Succeeded);
        Check("and it says why, because they have proved who they are",
            right.Outcome == SignInOutcome.Disabled);
        Check("a wrong password is not told the account is suspended",
            wrong.Outcome == SignInOutcome.WrongPassword);
    }

    /// <summary>
    /// The store has to survive a round trip through its own file, and it must never write the one
    /// thing the whole design is about not writing.
    /// </summary>
    private static void TheAccountStoreRoundTrips()
    {
        var path = Path.Combine(Path.GetTempPath(), $"opentrueview-users-{Guid.NewGuid():N}.json");

        try
        {
            var before = new Users()
                .With(Account("camera", "an-administrators-passphrase", UserRole.Admin))
                .With(Account("val", "a-viewers-passphrase", UserRole.Viewer));

            before.Save(path);
            var after = Users.Load(path);

            Check("every account survives the round trip", after.Accounts.Count == 2);
            Check("with its role intact", after.Find("camera")?.Role == UserRole.Admin);
            Check("and its password still verifying",
                after.Verify("val", "a-viewers-passphrase").Succeeded);

            var text = File.ReadAllText(path);
            Check("the file does not contain any password",
                !text.Contains("passphrase", StringComparison.OrdinalIgnoreCase));

            Check("an absent file is an empty store rather than an error",
                Users.Load(path + ".nope").Accounts.Count == 0);

            File.WriteAllText(path, "{ not json");
            var threw = false;
            try { Users.Load(path); } catch (InvalidDataException) { threw = true; }

            // "No accounts" is the state that offers to create an administrator, so a file that
            // will not parse must never be mistaken for one.
            Check("but a corrupt file is an error, never an empty store", threw);
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }

    /// <summary>
    /// API tokens - the credential for a caller that is not a browser, which both off-browser
    /// backlog items were blocked on. The properties pinned here are the ones whose failure is
    /// silent: a token that outranks its account, a token that survives its account's suspension,
    /// and a secret that reaches the file it must never reach.
    /// </summary>
    private static void ATokenActsAsItsAccountAndNeverOutranksIt()
    {
        var path = Path.Combine(Path.GetTempPath(), $"opentrueview-tokens-{Guid.NewGuid():N}.json");

        try
        {
            var secret = Users.NewTokenSecret();

            Check("a token wears its prefix, so a leak is recognisable for what it is",
                secret.StartsWith(Users.TokenPrefix) && secret.Length > 40);

            Check("and two tokens are never the same one",
                Users.NewTokenSecret() != Users.NewTokenSecret());

            var token = new ApiToken
            {
                Label = "home-assistant",
                Hash = Users.TokenHash(secret),
                Role = UserRole.Operator,
                Created = DateTimeOffset.Now,
                CreatedBy = "camera"
            };

            var admin = Users.WithToken(Account("camera", "an-administrators-passphrase", UserRole.Admin), token);
            var users = new Users().With(admin);

            var ok = users.VerifyToken(secret);
            Check("the issued token verifies, as its account", ok.Succeeded && ok.Account?.Name == "camera");

            Check("at the lesser of its cap and the account's role",
                ok.Effective == UserRole.Operator);

            Check("a token that is not this store's is unknown, whatever it looks like",
                users.VerifyToken(Users.NewTokenSecret()).Outcome == TokenOutcome.Unknown &&
                users.VerifyToken("").Outcome == TokenOutcome.Unknown &&
                users.VerifyToken("otv_almost").Outcome == TokenOutcome.Unknown);

            // The cap is a ceiling, never a grant. A token capped at admin on a viewer's account
            // acts as viewer - so demoting an account demotes every token it issued, on the very
            // next request, with nothing to revoke and nothing to remember.
            var viewer = Users.WithToken(
                Account("val", "a-viewers-passphrase", UserRole.Viewer),
                token with { Label = "ambitious", Hash = Users.TokenHash("otv_second") });

            Check("a token never outranks its account",
                new Users().With(viewer).VerifyToken("otv_second") is
                    { Succeeded: true } capped && capped.Effective == UserRole.Viewer);

            Check("suspending the account suspends its tokens, with nothing separate to remember",
                new Users().With(Users.WithDisabled(admin, true))
                    .VerifyToken(secret).Outcome == TokenOutcome.AccountDisabled);

            Check("and a revoked token is indistinguishable from one that never existed",
                new Users().With(Users.WithoutToken(admin, "home-assistant"))
                    .VerifyToken(secret).Outcome == TokenOutcome.Unknown);

            Check("revocation is by label, case-insensitively - it is how a token is named",
                Users.WithoutToken(admin, "HOME-ASSISTANT").Tokens.Count == 0);

            Check("and issuing under an existing label replaces rather than accumulates",
                Users.WithToken(admin, token with { Hash = Users.TokenHash("otv_rotated") })
                    .Tokens.Count == 1);

            // The property the whole model rests on: the secret exists in memory at issue and
            // nowhere afterwards. A store that wrote it would be a password file in the clear.
            // The secret is base64url, so a substring test on the raw file is sound for it -
            // and NOT for the hash, which is plain base64 whose '+' the JSON writer escapes as
            // a unicode sequence, so asserting the hash's presence textually fails on exactly
            // the hashes that contain one. It flaked once; the hash is asserted through a
            // reload instead, which is the property that matters anyway.
            users.Save(path);
            Check("the token itself never reaches the file",
                !File.ReadAllText(path).Contains(secret));

            var reloaded = Users.Load(path);
            Check("what the file holds is the hash, and it still verifies after the round trip",
                reloaded.Find("camera")?.Tokens.Single().Hash == token.Hash &&
                reloaded.VerifyToken(secret).Succeeded);

            Check("while a users.json from before tokens existed still loads",
                Users.Load(WriteTemp(path + ".old",
                    """{ "accounts": [ { "name": "old", "role": "admin", "hash": "aGFzaA==", "salt": "c2FsdA==" } ] }"""))
                    .Find("old")?.Tokens.Count == 0);

            Check("a label that would not survive a URL is refused",
                Users.ValidateTokenLabel("has spaces").Count == 1 &&
                Users.ValidateTokenLabel("has/slash").Count == 1 &&
                Users.ValidateTokenLabel("").Count == 1 &&
                Users.ValidateTokenLabel("home-assistant_2.0").Count == 0);
        }
        finally
        {
            try { File.Delete(path); } catch { }
            try { File.Delete(path + ".old"); } catch { }
        }
    }

    private static string WriteTemp(string path, string content)
    {
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>
    /// Whether the web app may listen where it is being asked to listen. Both directions matter:
    /// refuse the safe case and a fresh install has no way to create its first account; allow the
    /// unsafe one and the camera inventory is on the property network with nothing in front of it.
    /// </summary>
    private static void TheWebAppWillNotGoOnTheNetworkWithoutAccounts()
    {
        var nobody = new Users();
        var somebody = new Users().With(Account("camera", "an-administrators-passphrase", UserRole.Admin));

        Check("loopback with no accounts is allowed - that is the first-run state",
            WebExposure.Refusals(["http://127.0.0.1:5087"], nobody).Count == 0);

        Check("and so is localhost by name",
            WebExposure.Refusals(["http://localhost:5087"], nobody).Count == 0);

        // Over HTTPS, so what is being measured is the accounts rule and only that - a plain-HTTP
        // binding trips a second refusal of its own, and a check that counts both is a check that
        // passes for the wrong reason.
        Check("but the network with no accounts is refused",
            WebExposure.Refusals(["https://0.0.0.0:5443"], nobody).Count == 1);

        // The headless-install path: no accounts on the network is allowed only while a setup
        // code is in force, and never over plain HTTP, where the code would cross in the clear.
        Check("the network with no accounts is allowed behind a setup code",
            WebExposure.Refusals(["https://0.0.0.0:5443"], nobody, setupCodeArmed: true).Count == 0);

        Check("but not over plain HTTP, even with the code",
            WebExposure.Refusals(["http://0.0.0.0:5087"], nobody, plainHttpAcknowledged: true, setupCodeArmed: true).Count > 0);

        Check("the network with an administrator is allowed",
            WebExposure.Refusals(["https://192.168.20.19:5443"], somebody).Count == 0);

        Check("but not if that administrator has been suspended",
            WebExposure.Refusals(["https://192.168.20.19:5443"],
                new Users().With(Users.WithDisabled(somebody.Find("camera")!, true))).Count == 1);

        // The wildcard forms are exactly how somebody puts this on the network, and neither parses
        // as a host - so anything unparseable has to count as exposed.
        foreach (var wildcard in new[] { "http://+:5087", "http://*:5087", "not a url at all" })
            Check($"'{wildcard}' counts as exposed rather than as loopback",
                !WebExposure.IsLoopback(wildcard));

        Check("and nothing is warned about on loopback",
            WebExposure.Warnings(["http://127.0.0.1:5087"], somebody).Count == 0);

        // The setup code itself: made once, kept across restarts, forgiving about how it is
        // typed, exact about what it is, and gone once spent.
        var scratch = Path.Combine(Path.GetTempPath(), $"otv-setupcode-{Guid.NewGuid():N}");
        var file = Path.Combine(scratch, "setup-code");
        try
        {
            Check("no setup code until one is made", SetupCode.Read(file) is null && !SetupCode.Matches("anything", file));

            var code = SetupCode.Ensure(file);
            Check("a setup code is ten characters with no look-alikes",
                code.Length == 10 && !code.Any(c => "01OIL".Contains(c)), code);
            Check("and the same code comes back after a restart", SetupCode.Ensure(file) == code);
            Check("it matches as shown", SetupCode.Matches(SetupCode.Format(code), file));
            Check("and typed in lower case with spaces", SetupCode.Matches(" " + code.ToLowerInvariant()[..5] + " " + code[5..].ToLowerInvariant(), file));
            Check("a near miss does not match",
                !SetupCode.Matches(code[..9] + (code[9] == 'A' ? 'B' : 'A'), file));
            Check("an empty answer does not match", !SetupCode.Matches("", file) && !SetupCode.Matches(null, file));

            if (!OperatingSystem.IsWindows())
                Check("the setup code file is readable by its owner only",
                    (File.GetUnixFileMode(file) & (UnixFileMode.GroupRead | UnixFileMode.OtherRead)) == 0);

            SetupCode.Clear(file);
            Check("once spent it matches nothing", !SetupCode.Matches(code, file));

            var shown = SetupCode.OpenAt(["https://0.0.0.0:5443", "http://127.0.0.1:5087"]);
            Check("a wildcard binding is shown as this machine's own addresses, never as 0.0.0.0",
                shown.Count == CameraFinder.LocalSubnets().Count()
                && shown.All(u => !u.Contains("0.0.0.0") && !u.Contains("127.0.0.1") && u.EndsWith(":5443")),
                string.Join(", ", shown));
            Check("a named binding is shown as it is",
                SetupCode.OpenAt(["https://nvr.example:5443"]).SequenceEqual(["https://nvr.example:5443"]));
        }
        finally
        {
            try { Directory.Delete(scratch, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// The third half of "safe to expose", after the binding and the accounts. A start-up warning
    /// is read once by whoever typed the command; a password that has crossed the network in the
    /// clear cannot be un-crossed. So this is a refusal, with a way past it for the one legitimate
    /// case - something in front is already terminating TLS.
    /// </summary>
    private static void APasswordIsNotPutOnTheNetworkInTheClear()
    {
        var somebody = new Users().With(Account("camera", "an-administrators-passphrase", UserRole.Admin));

        Check("plain HTTP off loopback is refused even with an administrator",
            WebExposure.Refusals(["http://192.168.20.19:5087"], somebody)
                .Any(r => r.Contains("in the clear")));

        Check("HTTPS off loopback is allowed",
            WebExposure.Refusals(["https://192.168.20.19:5443"], somebody).Count == 0);

        Check("plain HTTP on loopback is still the ordinary way to run this",
            WebExposure.Refusals(["http://127.0.0.1:5087"], somebody).Count == 0);

        Check("--insecure-http gets past it, for a reverse proxy that terminates TLS itself",
            WebExposure.Refusals(["http://192.168.20.19:5087"], somebody, plainHttpAcknowledged: true).Count == 0);

        Check("and having said so is then warned about on every start, not just the first",
            WebExposure.Warnings(["http://192.168.20.19:5087"], somebody, plainHttpAcknowledged: true)
                .Any(w => w.Contains("--insecure-http")));

        Check("acknowledging plain HTTP does not also excuse having no accounts",
            WebExposure.Refusals(["http://192.168.20.19:5087"], new Users(), plainHttpAcknowledged: true).Count == 1);

        Check("a mixed binding is judged on the plain half",
            WebExposure.Refusals(["https://0.0.0.0:5443", "http://0.0.0.0:5087"], somebody).Count == 1);

        Check("https anywhere in the binding is what calls for a certificate",
            WebExposure.WantsHttps(["http://127.0.0.1:5087", "https://0.0.0.0:5443"]));
    }

    /// <summary>
    /// The link to a camera's own web interface, which most of the health page's advice ends by
    /// telling somebody to open.
    ///
    /// <para>It is built from the host and never from a stored URL, and this is what pins that:
    /// <c>.17</c> hands out URIs with a working credential in them - its snapshot URI in plain
    /// text and its stream URI as the MD5 the camera actually accepts - so anything that trimmed
    /// a stored URL back to its origin would put a live credential in an href, in browser history
    /// and in a Referer header. That is the leak <see cref="ProfilePicker.StripCredentials"/>
    /// exists to stop, and this is the second place it could have happened.</para>
    /// </summary>
    private static void ALinkToACameraNeverCarriesItsCredential()
    {
        Check("an address becomes a link",
            CameraWeb.UrlForHost("192.168.20.17") == "http://192.168.20.17/");

        Check("and a host name does too",
            CameraWeb.UrlForHost("front-gate") == "http://front-gate/");

        // Port 80, not the ONVIF port. Reolink answers ONVIF on 8000 and its web interface on 80,
        // so reusing the discovered service port - the obvious shortcut, since it is already
        // stored - would send four of the fourteen somewhere that is not their UI.
        Check("a full ONVIF service URL keeps only the host",
            CameraWeb.UrlForHost("http://192.168.20.20:8000/onvif/device_service") == "http://192.168.20.20/");

        foreach (var smuggled in new[]
                 {
                     "admin:123456@192.168.20.17",
                     "192.168.20.17/stream0?username=admin&password=e10adc39",
                     "192.168.20.17 ",
                     "http://admin:123456@192.168.20.17/onvif/device_service"
                 })
        {
            var url = CameraWeb.UrlForHost(smuggled);

            Check($"'{smuggled.Trim()}' yields no credential",
                url is null || (!url.Contains('@') && !url.Contains("password") && !url.Contains("123456")),
                url ?? "refused");
        }

        Check("an IPv6 address is bracketed, or it is not a URL at all",
            CameraWeb.UrlForHost("::1") == "http://[::1]/");

        Check("and a camera with no host has no link",
            CameraWeb.UrlFor(new CameraConfig { Id = "cam-1" }) is null);
    }

    /// <summary>
    /// The running order, which every surface reads from one list.
    ///
    /// <para>There is no position field on purpose - the list already had an order and every page
    /// already rendered it, so the only thing missing was a way to change it. A second source of
    /// truth about the same thing is a second source of truth that eventually disagrees, most
    /// obviously after a camera is removed.</para>
    /// </summary>
    private static void OneListIsTheOrderEverySurfaceShows()
    {
        var config = new OpenTrueViewConfig
        {
            Cameras = new[] { "a", "b", "c", "d" }
                .Select(id => new CameraConfig { Id = id, Host = "10.0.0.1" }).ToList()
        };

        Check("a full order is taken as given",
            Ids(config.Reorder(["d", "c", "b", "a"])) == "d,c,b,a");

        // A caller moving one camera should not have to enumerate the fleet correctly to do it -
        // a caller that had to would eventually drop one, and dropping one silently loses a
        // camera from every page at once.
        Check("a partial order is a prefix, and the rest keep their places",
            Ids(config.Reorder(["c"])) == "c,a,b,d");

        // The trap the prefix sets for a caller that draws only part of the fleet, named here
        // rather than left to be met. The live wall draws ENABLED cameras only, so posting the
        // whole of what it draws is a partial list to this - and every camera it omitted would be
        // swept to the end of the fleet as a side effect of dragging one tile, silently, and
        // invisibly on a site where nothing is disabled. The wall deals its ids back into the
        // enabled slots instead; this is the behaviour that makes it have to.
        Check("a filtered list posted whole pushes what it left out to the end",
            Ids(config.Reorder(["a", "b", "d"])) == "a,b,d,c");

        Check("an id that is not configured is ignored rather than refused",
            Ids(config.Reorder(["z", "b"])) == "b,a,c,d");

        // A repeat would otherwise duplicate the camera, which is then saved twice and recorded
        // from twice - two recorders on one camera, from a typo in a request body.
        Check("a repeated id does not duplicate a camera",
            Ids(config.Reorder(["b", "b", "a"])) == "b,a,c,d" && config.Reorder(["b", "b"]).Cameras.Count == 4);

        Check("moving to the front", Ids(config.MoveCamera(config.Cameras[2], 1)) == "c,a,b,d");
        Check("moving to the end", Ids(config.MoveCamera(config.Cameras[0], 4)) == "b,c,d,a");
        Check("moving one place", Ids(config.MoveCamera(config.Cameras[0], 2)) == "b,a,c,d");

        // Off either end is clamped rather than thrown: this arrives from a text field and from a
        // command line, and refusing 0 or 99 would be a worse answer than "first" and "last".
        Check("a position off the front is clamped", Ids(config.MoveCamera(config.Cameras[3], -5)) == "d,a,b,c");
        Check("and off the end", Ids(config.MoveCamera(config.Cameras[0], 99)) == "b,c,d,a");

        Check("nothing is lost or gained by any of it", config.MoveCamera(config.Cameras[0], 3).Cameras.Count == 4);

        static string Ids(OpenTrueViewConfig c) => string.Join(',', c.Cameras.Select(x => x.Id));
    }

    /// <summary>
    /// Which days a camera has footage for, which is what the review page's day picker offers.
    ///
    /// <para>The picker used to ask a continuous-only day list, which knew
    /// only about the substream tier - so a day with motion clips and no continuous segments was
    /// <b>absent from the picker entirely</b> and its clips unreachable from the review page,
    /// while the archive listed them perfectly well. Footage that exists and cannot be found is
    /// the one failure this page exists to prevent, so the clips-only day is the check that
    /// matters most here.</para>
    /// </summary>
    private static void ADayWithClipsAndNoSubstreamIsStillADayWithFootage()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            var config = new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = root },
                Cameras = [new CameraConfig { Id = "cam-1", Host = "10.0.0.1" }]
            };

            Both("2026-08-19", clips: 4, segments: 12);   // an ordinary day
            Day("2026-08-18", clips: 3, segments: 0);     // clips, and the safety net was off
            Day("2026-08-17", clips: 0, segments: 9);     // quiet: the net ran and nothing fired
            Day("2026-08-16", clips: 0, segments: 0);     // a folder the recorder opened and left

            var days = FootageCalendar.For(config, "cam-1");

            Check("every day that has anything is offered", days.Count == 3);
            Check("newest first, which is how the picker reads", days[0].Day.Day == 19);

            Check("a day with clips and no substream is not invisible",
                days.Any(d => d.Day.Day == 18 && d is { Clips: 3, Segments: 0, ClipsOnly: true }));

            Check("a quiet day is a day - the safety net ran and nothing triggered",
                days.Any(d => d.Day.Day == 17 && d is { Clips: 0, Segments: 9, ContinuousOnly: true }));

            Check("but an empty day folder is not, because offering it offers an empty page",
                days.All(d => d.Day.Day != 16));

            Check("the two tiers are counted separately and not double-counted",
                days.First(d => d.Day.Day == 19) is { Clips: 4, Segments: 12 });

            Check("a camera that is not configured has no days",
                FootageCalendar.For(config, "cam-nope").Count == 0);

            Check("and neither does a root that is not there",
                FootageCalendar.For(config with { Storage = new StorageOptions { Root = root + "-gone" } },
                    "cam-1").Count == 0);

            void Day(string date, int clips, int segments)
            {
                var dir = Path.Combine(root, "cam-1", date);
                Directory.CreateDirectory(dir);

                for (var i = 0; i < clips; i++)
                {
                    // Written with the sidecar and thumbnail that really sit beside a clip, so a
                    // pattern that over-matched them would be caught here rather than by somebody
                    // wondering why a day claims three times its clips.
                    var clip = Path.Combine(dir, $"clip-{i}.mp4");
                    File.WriteAllText(clip, "x");
                    File.WriteAllText(clip + ".json", "{}");
                    File.WriteAllText(clip + ".jpg", "x");
                }

                if (segments == 0) return;

                var cont = Path.Combine(dir, OpenTrueViewConfig.ContinuousFolder);
                Directory.CreateDirectory(cont);
                for (var i = 0; i < segments; i++) File.WriteAllText(Path.Combine(cont, $"cont-{i}.mp4"), "x");
            }

            void Both(string date, int clips, int segments) => Day(date, clips, segments);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// The "what would happen if I bound it here" preview, which runs a proposed binding through
    /// the same rules that will decide when somebody actually tries it.
    ///
    /// <para><b>The URL has to be parsed before the rules run.</b> Found by typing nonsense into
    /// the box on the page: <see cref="WebExposure"/> correctly treats anything unparseable as
    /// exposed - failing towards the dangerous reading is the whole point of it - but nothing
    /// downstream objects to a string with no scheme, so the preview answered "it would start" for
    /// <c>not a url at all</c>, which Kestrel would refuse to bind. Wrong in the reassuring
    /// direction is the one way a preview must not be wrong.</para>
    /// </summary>
    private static void APreviewMustNotBeWrongInTheReassuringDirection()
    {
        var somebody = new Users().With(Account("camera", "an-administrators-passphrase", UserRole.Admin));

        Check("nonsense is refused rather than reported as fine",
            WebServerInfo.Preview("not a url at all", somebody).Refusals.Count == 1);

        Check("and so is a bare host with no scheme",
            WebServerInfo.Preview("192.168.20.19:5087", somebody).Refusals.Count == 1);

        Check("and a scheme the server does not speak",
            WebServerInfo.Preview("ftp://0.0.0.0:5087", somebody).Refusals.Count == 1);

        Check("and a port that is not one",
            WebServerInfo.Preview("https://0.0.0.0:70000", somebody).Refusals.Count == 1);

        // The wildcard forms are exactly how somebody puts this on the network, and neither is a
        // legal URI host - so a preview that went through Uri.TryCreate would refuse the very case
        // it exists to warn about.
        foreach (var url in new[] { "https://+:5443", "https://*:5443", "https://0.0.0.0:5443",
                                    "http://127.0.0.1:5087", "https://[::1]:5443", "https://nvr.example" })
            Check($"'{url}' is something the server could listen on", WebServerInfo.IsListenable(url));

        Check("a good binding previews as startable",
            WebServerInfo.Preview("https://0.0.0.0:5443", somebody).Refusals.Count == 0);

        Check("and a bad one carries the real refusal, not a summary of it",
            WebServerInfo.Preview("http://0.0.0.0:5087", somebody).Refusals
                .Any(r => r.Contains("in the clear")));

        Check("an address on this network is private, not public",
            WebServerInfo.Scope(System.Net.IPAddress.Parse("192.168.20.19")) == "private" &&
            WebServerInfo.Scope(System.Net.IPAddress.Parse("10.1.2.3")) == "private" &&
            WebServerInfo.Scope(System.Net.IPAddress.Parse("172.20.0.1")) == "private");

        Check("and one outside those ranges is public",
            WebServerInfo.Scope(System.Net.IPAddress.Parse("8.8.8.8")) == "public");

        Check("loopback is neither", WebServerInfo.Scope(System.Net.IPAddress.Loopback) == "loopback");

        // Scoped, because this host reaches the internet: an unscoped inbound allow does not open
        // a port to the property, it opens one to everybody. The NTP rule learned this first.
        //
        // Every dialect, not only this platform's. Off Windows there is no single firewall - ufw,
        // firewalld and bare nftables are three syntaxes - and a branch that dropped the source
        // would open the port to everybody on exactly the host this project has never run on.
        foreach (var tool in new[] { "windows", "ufw", "firewalld", "nftables", "unknown" })
        {
            var command = HostFirewall.AllowCommand(5443, "tcp", "192.168.20.0/24", tool);

            Check($"the {tool} firewall command is scoped to the camera network",
                command.Contains("192.168.20.0/24", StringComparison.Ordinal), command);

            Check($"and it names the port asked for", command.Contains("5443", StringComparison.Ordinal));
        }

        // A host with none of them recognised gets all three rather than a guess, and each is on
        // its own line because the page renders them as separate commands.
        var unknown = HostFirewall.AllowCommand(5443, "tcp", "192.168.20.0/24", "unknown");
        Check("an unrecognised host is offered every dialect",
            unknown.Split('\n').Length == 3
            && unknown.Contains("ufw") && unknown.Contains("nft") && unknown.Contains("firewall-cmd"));

        // firewalld's rule is permanent and therefore not in force until it is reloaded. One
        // without the other is either a rule that vanishes at reboot or one that never applied.
        var firewalld = HostFirewall.AllowCommand(5443, "tcp", "192.168.20.0/24", "firewalld");
        Check("firewalld gets both the permanent rule and the reload",
            firewalld.Contains("--permanent") && firewalld.Contains("--reload"));

        // Whatever it detects, it must be a name FirewallCommand has a branch for.
        Check("the detected tool is one the command generator knows",
            HostFirewall.Tool() is "windows" or "ufw" or "firewalld" or "nftables" or "unknown",
            HostFirewall.Tool());

        Check("and on this host that is the Windows one",
            !OperatingSystem.IsWindows() || HostFirewall.Tool() == "windows");

        // The advice for making this host answer NTP for the cameras. Text rather than code, and
        // wrong advice is worse than none - a `w32tm` line on a Linux box is an afternoon lost.
        var ntp = ConfigCommands.NtpServerAdvice();

        Check("the NTP advice is for the platform it is printed on",
            OperatingSystem.IsWindows()
                ? ntp.Contains("w32time") && !ntp.Contains("systemctl")
                : ntp.Contains("systemctl") && !ntp.Contains("w32time"),
            ntp.Split('\n')[0]);

        // It always ends in the firewall rule, in the right dialect and scoped - the port is no
        // use open if the cameras cannot reach it, and no business open to anyone else.
        Check("and it carries the scoped UDP/123 rule",
            ntp.Contains("192.168.20.0/24") && ntp.Contains("123"));
    }

    /// <summary>
    /// The internet-exposure check: what can be learned from inside a router, and what must not
    /// be claimed. The STUN parsing is pinned from synthetic responses because the alternative is
    /// a check that needs the internet; the judgement is pinned in the directions it must not be
    /// wrong in - it never claims to know from inside whether a forward works, and it never
    /// rounds the readiness answer up to a blessing.
    /// </summary>
    private static void AForwardIsOnlyVisibleFromOutsideTheRouter()
    {
        var txn = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 };

        var request = InternetExposure.BindingRequest(txn);
        Check("a binding request is 20 bytes of type 1 under the magic cookie",
            request.Length == 20 && request[0] == 0 && request[1] == 1 &&
            request[4] == 0x21 && request[5] == 0x12 && request[6] == 0xA4 && request[7] == 0x42);

        // One attribute in a binding success, assembled by hand so the parser is driven by wire
        // bytes rather than by its own encoder.
        byte[] Response(int attrType, byte[] value, byte[]? cookie = null, byte[]? id = null)
        {
            var r = new byte[20 + 4 + value.Length];
            r[0] = 0x01; r[1] = 0x01;
            r[2] = 0; r[3] = (byte)(4 + value.Length);
            (cookie ?? [0x21, 0x12, 0xA4, 0x42]).CopyTo(r, 4);
            (id ?? txn).CopyTo(r, 8);
            r[20] = (byte)(attrType >> 8); r[21] = (byte)attrType;
            r[22] = 0; r[23] = (byte)value.Length;
            value.CopyTo(r, 24);
            return r;
        }

        // XOR-MAPPED-ADDRESS carrying 203.0.113.7 - the bytes on the wire are the address XORed
        // with the cookie, so a parser that skips the unmasking reads a different address that
        // looks just as plausible.
        var xored = new byte[] { 0, 0x01, 0x21, 0x12,
            203 ^ 0x21, 0 ^ 0x12, 113 ^ 0xA4, 7 ^ 0x42 };

        Check("an XOR-mapped address decodes to the address it hides",
            InternetExposure.MappedAddress(Response(0x0020, xored), txn)?.ToString() == "203.0.113.7");

        var plain = new byte[] { 0, 0x01, 0x13, 0xC4, 203, 0, 113, 7 };

        Check("and the plain pre-XOR form still reads",
            InternetExposure.MappedAddress(Response(0x0001, plain), txn)?.ToString() == "203.0.113.7");

        Check("a response to somebody else's transaction is nobody's answer",
            InternetExposure.MappedAddress(Response(0x0020, xored, id: new byte[12]), txn) is null);

        Check("and so is one without the magic cookie",
            InternetExposure.MappedAddress(Response(0x0020, xored, cookie: [1, 2, 3, 4]), txn) is null);

        var error = Response(0x0020, xored);
        error[0] = 0x01; error[1] = 0x11;
        Check("an error response is not an address",
            InternetExposure.MappedAddress(error, txn) is null);

        Check("a truncated response answers null rather than throwing",
            InternetExposure.MappedAddress(Response(0x0020, xored).AsSpan(0, 22), txn) is null);

        // The judgement half, driven without a network.
        var seen = new PublicAddress("203.0.113.7", "stun.example", null);

        var looped = InternetExposure.Describe(exposed: false, encrypted: true, port: 5087, seen);
        Check("loopback-only means a forward has nothing to reach, and there is no test URL",
            looped.TestUrl is null && looped.CanBeSaidFromHere.Contains("loopback"));

        var bound = InternetExposure.Describe(exposed: true, encrypted: true, port: 5443, seen);
        Check("bound to the network, the test is a URL at the public address",
            bound.TestUrl == "https://203.0.113.7:5443/", bound.TestUrl);

        Check("and it never claims a forward is visible from inside the router",
            bound.CanBeSaidFromHere.Contains("outside the router"));

        var unseen = InternetExposure.Describe(exposed: true, encrypted: true, port: 5443,
            new PublicAddress(null, null, "No STUN server answered."));
        Check("no public address means no test URL, with the failure carried rather than reworded",
            unseen.TestUrl is null && unseen.CanBeSaidFromHere.Contains("No STUN server answered."));

        var console = InternetExposure.Describe(exposed: null, encrypted: null, port: null, seen);
        Check("a console that cannot know the binding says whose question that is",
            console.TestUrl is null && console.CanBeSaidFromHere.Contains("--urls"));

        // The first run of this asserted "it is serving plain HTTP" from a console that had just
        // said it could not know the binding - a confident claim about the wrong question. An
        // unknown scheme now claims neither direction, and a known one still gets its line.
        Check("an unknown binding claims nothing about HTTP either way",
            !console.Gaps.Any(g => g.Contains("plain HTTP")) &&
            !console.Standing.Any(s => s.Contains("encrypted")));

        Check("and a known plain-HTTP binding is named as the gap it is",
            InternetExposure.Describe(exposed: true, encrypted: false, port: 5087, seen)
                .Gaps.Any(g => g.Contains("plain HTTP")));

        // The readiness answer must never round up to "ready": the certificate and the missing
        // second factor are gaps on every shape of the report, and the advice is a VPN.
        foreach (var (name, report) in new[] { ("loopback", looped), ("bound", bound), ("console", console) })
        {
            Check($"the {name} report names the certificate gap and the missing second factor",
                report.Gaps.Any(g => g.Contains("vouches for the certificate")) &&
                report.Gaps.Any(g => g.Contains("second factor")));

            Check($"and the {name} advice is a VPN rather than a blessing",
                report.Advice.Contains("VPN"));
        }

        // The wildcard binding is exactly what somebody hands this check, and Uri cannot parse it.
        Check("a wildcard binding still yields its port",
            WebServerInfo.PortOf("https://+:5443") == 5443 && WebServerInfo.PortOf("https://*:5443/") == 5443);

        // The port a forward must target, which stopped being "the first binding's" the day a
        // site could bind a full-site port and an API-only port at once. Measured before this
        // was fixed: the report named the loopback port, so the honest test would have failed on
        // a working router. The tripwire is the mixed case, in the order that gets it wrong.
        static WebServerFacts Bound(params string[] urls) => new(
            urls.ToList(), [], Encrypted: true, Exposed: urls.Any(u => !WebExposure.IsLoopback(u)),
            AdministratorExists: true, new FirewallReport("windows", "on"), null);

        Check("with a loopback site binding and an exposed API binding, the forward port is the exposed one",
            Bound("https://127.0.0.1:5443", "https://0.0.0.0:5444").ForwardPort == 5444);

        Check("the first binding's port is still right when it is the exposed one",
            Bound("https://0.0.0.0:5443", "https://127.0.0.1:5444").ForwardPort == 5443);

        Check("nothing exposed means no port for a forward to target",
            Bound("https://127.0.0.1:5443").ForwardPort is null);

        Check("a wildcard exposed binding yields its port here too",
            Bound("https://127.0.0.1:5443", "https://+:5444").ForwardPort == 5444);

        // An API-only forward is a materially different exposure, and the report has to say so
        // rather than pricing a door that is not on that port. The sharpest of these is the
        // test: a browser meets an empty 401 there, which is success and reads like failure.
        var api = InternetExposure.Describe(
            exposed: true, encrypted: true, port: 5444, seen, apiOnly: true);

        Check("an API-only forward says a 401 in a browser is success rather than a broken forward",
            api.CanBeSaidFromHere.Contains("401") &&
            api.CanBeSaidFromHere.Contains("that is success"));

        Check("it stands on there being no form, no pages and no cookie to attack",
            api.Standing.Any(s => s.Contains("no sign-in form")));

        Check("and on the credential being a token rather than a password",
            api.Standing.Any(s => s.Contains("256-bit token")));

        Check("the second-factor gap is not priced on a binding that has no password sign-in",
            !api.Gaps.Any(g => g.Contains("second factor")) &&
            api.Gaps.Any(g => g.Contains("a token is the whole of a request")));

        Check("the certificate is still a gap, worded for what is doing the trusting",
            api.Gaps.Any(g => g.Contains("vouches for the certificate")) &&
            api.Gaps.Any(g => g.Contains("has not been paired")));

        Check("a VPN is still named as the stronger answer, without calling the narrow forward raw",
            api.Advice.Contains("VPN") && !api.Advice.Contains("A raw port forward"));

        Check("and the full-site report is unchanged by any of it",
            bound.Gaps.Any(g => g.Contains("second factor")) &&
            !bound.Standing.Any(s => s.Contains("no sign-in form")));
    }

    /// <summary>
    /// Dynamic DNS: the loop that keeps a hostname pointed at this site. The two directions it
    /// must not be wrong in: it must never read a provider's refusal - or a word it does not know
    /// - as success, and it must never hammer updates the record does not need, because the
    /// protocol's own <c>abuse</c> answer is how a provider account gets blocked. And the
    /// credential must never appear in the URL, because URLs land in logs on both ends.
    /// </summary>
    private static void ADnsRecordIsRewrittenOnlyWhenTwoAnswersDisagree()
    {
        // The provider's one-word answers, including the ones that must stop a loop for good.
        Check("good and nochg are the two happy answers, with the raw word kept",
            DynamicDns.ParseAnswer("good 203.0.113.7").Answer == DdnsAnswer.Updated &&
            DynamicDns.ParseAnswer("nochg 203.0.113.7").Answer == DdnsAnswer.Unchanged);

        Check("and they read however the provider cases and pads them",
            DynamicDns.ParseAnswer("  GOOD 203.0.113.7\r\n").Answer == DdnsAnswer.Updated);

        foreach (var word in new[] { "badauth", "nohost", "notfqdn", "abuse", "badagent" })
            Check($"'{word}' stops a loop for good rather than being retried into a blocked account",
                DynamicDns.ParseAnswer(word).Answer == DdnsAnswer.RefusedForGood);

        foreach (var word in new[] { "911", "dnserr", "servererror" })
            Check($"'{word}' is the provider's trouble, worth retrying",
                DynamicDns.ParseAnswer(word).Answer == DdnsAnswer.TryAgainLater);

        Check("a word this build does not know is never read as success",
            DynamicDns.ParseAnswer("flibber").Answer == DdnsAnswer.TryAgainLater &&
            DynamicDns.ParseAnswer("").Answer == DdnsAnswer.TryAgainLater);

        // The request: name and address in the query, credential in the header and nowhere else.
        var ddns = new DdnsOptions { Hostname = "example.dynu.net", Username = "somebody" };

        using var request = DynamicDns.UpdateRequest(ddns, "203.0.113.7", "hunter-two");
        var url = request.RequestUri!.ToString();

        Check("the update names the host and the address",
            url.Contains("hostname=example.dynu.net") && url.Contains("myip=203.0.113.7"));

        Check("and the default endpoint is Dynu's",
            url.StartsWith(DynamicDns.DynuUpdateUrl, StringComparison.Ordinal));

        Check("the credential is never in the URL",
            !url.Contains("hunter-two") && !url.Contains("somebody"));

        Check("it is in the Authorization header, as the dyndns2 protocol wants",
            request.Headers.Authorization is { Scheme: "Basic" } auth &&
            System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(auth.Parameter!))
                == "somebody:hunter-two");

        using var custom = DynamicDns.UpdateRequest(
            ddns with { UpdateUrl = "https://elsewhere.example/update?zone=z" }, "203.0.113.7", "x");
        Check("a provider whose endpoint already carries a query is joined rather than broken",
            custom.RequestUri!.ToString().Contains("?zone=z&hostname="));

        // The judgement: update only when the name and the site disagree, and not even then if
        // this loop just pushed the same address - that is DNS lag, not a stale record.
        Check("agreement means nothing to do",
            !DynamicDns.ShouldUpdate("203.0.113.7", "203.0.113.7", null, null));

        Check("no public address means no business rewriting DNS records",
            !DynamicDns.ShouldUpdate("198.51.100.1", null, null, null));

        Check("a stale record earns an update",
            DynamicDns.ShouldUpdate("198.51.100.1", "203.0.113.7", null, null));

        Check("and so does a name that does not resolve, which is what a typo answers as nohost",
            DynamicDns.ShouldUpdate(null, "203.0.113.7", null, null));

        Check("but a push made minutes ago is trusted over lagging DNS",
            !DynamicDns.ShouldUpdate("198.51.100.1", "203.0.113.7", "203.0.113.7", TimeSpan.FromMinutes(5)));

        Check("while one made long ago is not",
            DynamicDns.ShouldUpdate("198.51.100.1", "203.0.113.7", "203.0.113.7", TimeSpan.FromHours(2)));

        // What a settings-page save reports moving, in the table's vocabulary. The password
        // compares by Secret's value equality, which does the right thing for the page's one
        // flow: a blank field carries the stored instance through, a typed one is a new secret.
        var stored = ddns with { Password = Secret.Plain("kept") };

        Check("a save that moved nothing says nothing",
            SettingChanges.BetweenDdns(stored, stored with { }).Count == 0);

        Check("switching on or off is one fact rather than four",
            SettingChanges.BetweenDdns(null, stored).SequenceEqual(["ddns"]) &&
            SettingChanges.BetweenDdns(stored, null).SequenceEqual(["ddns"]) &&
            SettingChanges.BetweenDdns(null, null).Count == 0);

        Check("a moved hostname and a kept password is exactly one key",
            SettingChanges.BetweenDdns(stored, stored with { Hostname = "other.dynu.net" })
                .SequenceEqual(["ddnsHostname"]));

        Check("and a re-entered password is reported as the change it is",
            SettingChanges.BetweenDdns(stored, stored with { Password = Secret.Plain("retyped") })
                .SequenceEqual(["ddnsPassword"]));

        // The block survives the config round trip, so the recorder reads what the console wrote.
        var temp = Path.Combine(Path.GetTempPath(), $"otv-ddns-{Guid.NewGuid():N}.json");
        var log = Path.Combine(Path.GetTempPath(), $"otv-ddns-{Guid.NewGuid():N}.jsonl");

        try
        {
            var config = new OpenTrueViewConfig
            {
                Ddns = ddns with { Password = Secret.Plain("") }
            };
            config.Save(temp);

            var back = OpenTrueViewConfig.Load(temp);
            Check("the ddns block round-trips through the config file",
                back.Ddns is { Configured: true, Hostname: "example.dynu.net", Username: "somebody" });

            Check("and an absent block reads as not configured rather than as anything else",
                new OpenTrueViewConfig().Ddns is null);

            // The audit entry, with what must not be in it.
            SiteEvents.DdnsChanged(Actor.AtTheConsole(),
                null, ddns with { Password = Secret.Plain("super-secret-value") }, log);

            var written = File.ReadAllText(log);
            Check("changing the arrangement is recorded, by hostname",
                written.Contains(EventLog.DdnsChanged) && written.Contains("example.dynu.net"));

            Check("and the credential never reaches the log",
                !written.Contains("super-secret-value"));
        }
        finally
        {
            try { File.Delete(temp); } catch { }
            try { File.Delete(log); } catch { }
        }
    }

    /// <summary>
    /// Reading a camera's MAC out of its <c>GetNetworkInterfaces</c> answer.
    ///
    /// <para><b>The namespace split is the whole of this check.</b> The wrapper element is in the
    /// device WSDL namespace and everything inside it is in the ONVIF <i>schema</i> namespace, and
    /// reading the lot as one finds nothing on every camera - which is indistinguishable from a
    /// fleet that refuses the call, and is exactly what it looked like for one round of live
    /// probing before the parsing was pulled out and given a response to work on.</para>
    /// </summary>
    private static void ACameraSaysWhichCameraItIs()
    {
        System.Xml.Linq.XNamespace tds = "http://www.onvif.org/ver10/device/wsdl";
        System.Xml.Linq.XNamespace tt = "http://www.onvif.org/ver10/schema";

        // Shaped exactly as this fleet answers, down to the namespaces.
        System.Xml.Linq.XElement Interface(string token, bool enabled, string mac) =>
            new(tds + "NetworkInterfaces",
                new System.Xml.Linq.XAttribute("token", token),
                new System.Xml.Linq.XElement(tt + "Enabled", enabled ? "true" : "false"),
                new System.Xml.Linq.XElement(tt + "Info",
                    new System.Xml.Linq.XElement(tt + "Name", token),
                    new System.Xml.Linq.XElement(tt + "HwAddress", mac),
                    new System.Xml.Linq.XElement(tt + "MTU", "1500")));

        var body = new System.Xml.Linq.XElement(tds + "GetNetworkInterfacesResponse",
            Interface("eth0", true, "EC:71:DB:8B:2E:B5"));

        Check("the MAC is read out of the schema namespace, not the WSDL one",
            OnvifDevice.MacFrom(body) == "EC:71:DB:8B:2E:B5");

        // A camera with a disabled second interface must not report the one not carrying video.
        var twoNics = new System.Xml.Linq.XElement(tds + "GetNetworkInterfacesResponse",
            Interface("eth1", false, "00:11:22:33:44:55"),
            Interface("eth0", true, "EC:71:DB:8B:2E:B5"));

        Check("the interface that is up wins over one that is listed first",
            OnvifDevice.MacFrom(twoNics) == "EC:71:DB:8B:2E:B5");

        // Nothing enabled at all still beats reporting nothing - it is the only address there is.
        var noneUp = new System.Xml.Linq.XElement(tds + "GetNetworkInterfacesResponse",
            Interface("eth0", false, "44:A6:42:5A:B6:9F"));

        Check("and a camera with nothing marked enabled still yields its address",
            OnvifDevice.MacFrom(noneUp) == "44:A6:42:5A:B6:9F");

        Check("a response with no address at all is null, not an error",
            OnvifDevice.MacFrom(new System.Xml.Linq.XElement(tds + "GetNetworkInterfacesResponse")) is null);

        // One spelling, because a listing showing three formats invites somebody to conclude two
        // of them are different kinds of thing.
        foreach (var written in new[] { "ec:71:db:8b:2e:b5", "EC-71-DB-8B-2E-B5", "ec71db8b2eb5", "EC71DB8B2EB5" })
            Check($"'{written}' normalises to one spelling",
                OnvifDevice.NormaliseMac(written) == "EC:71:DB:8B:2E:B5");

        // All-zero is what a camera returns when it does not know its own address, and reporting
        // that as an identity would be worse than reporting nothing - two cameras would "match".
        Check("all-zero is not an identity", OnvifDevice.NormaliseMac("00:00:00:00:00:00") is null);
        Check("and neither is a truncated one", OnvifDevice.NormaliseMac("EC:71:DB") is null);
        Check("nor an empty answer", OnvifDevice.NormaliseMac("") is null && OnvifDevice.NormaliseMac(null) is null);
    }

    // ------------------------------------------------------------------ machine state

    /// <summary>
    /// The panel's judgement about connections, which is the only thing on it that decides
    /// anything rather than reporting it.
    ///
    /// <para>The first version counted every established connection per camera and would have
    /// been wrong on its first reading against the live fleet: Blue Iris holds two RTSP sessions
    /// per camera <i>and</i> one HTTP, so twelve of the fourteen sit at three connections while
    /// perfectly healthy. A panel that raised a concern about that would have been switched off
    /// within a week, and the leak it exists to catch would then go unseen. Split on the port,
    /// because RTSP is what a leak is made of.</para>
    /// </summary>
    private static void AHealthyFleetDoesNotLookLikeALeak()
    {
        // Exactly what this fleet reads today: Blue Iris on two RTSP plus an HTTP connection.
        var healthy = Sample([new CameraConnections("cam-22", "192.168.20.22", Rtsp: 2, Http: 1)]);

        Check("three connections with two RTSP is what healthy looks like here",
            healthy.Concerns.Count == 0);

        Check("and the total is still reported, because it is what somebody is looking at",
            healthy.Connections.ByCamera[0].Count == 3);

        // Two from Blue Iris, two from `run`, one from the wall. The ceiling has headroom over
        // the worst legitimate case on purpose - an alarm that fires on a busy afternoon is an
        // alarm nobody reads by the time it means something.
        var busy = Sample([new CameraConnections("cam-22", "192.168.20.22", Rtsp: 5, Http: 1)]);

        Check("everything OpenTrueView and Blue Iris can legitimately hold at once is not a concern",
            busy.Concerns.Count == 0);

        var leaking = Sample([new CameraConnections("cam-32", "192.168.20.32", Rtsp: 9, Http: 1)]);

        Check("nine RTSP sessions on one camera is",
            leaking.Concerns.Any(c => c.Contains("cam-32") && c.Contains("RTSP")));

        // A camera answering a lot of HTTP is the snapshot path doing its job, or somebody with
        // its web UI open. It is not a leak and must not read as one.
        var chatty = Sample([new CameraConnections("cam-26", "192.168.20.26", Rtsp: 2, Http: 12)]);

        Check("but a pile of HTTP connections is the snapshot path, not a leak",
            chatty.Concerns.Count == 0);

        static MachineSample Sample(List<CameraConnections> cameras) => new(
            DateTimeOffset.Now, "test", "test", 1, TimeSpan.Zero,
            new MemorySample(64L * 1024 * 1024 * 1024, 32L * 1024 * 1024 * 1024),
            [], 0, 0,
            new ConnectionSample(cameras.Sum(c => c.Count), cameras, 0),
            [new VolumeInfo("V:\\", "Vid1", 4_000_000_000_000, 1_600_000_000_000, false, "NTFS")],
            "V:\\");
    }

    /// <summary>
    /// CPU is a rate between two readings, so the first sample of a session has nothing to be a
    /// rate against. It reports null rather than zero, because "not measured yet" and "idle" are
    /// different and a page that draws them alike says a busy recorder is asleep.
    /// </summary>
    private static void CpuIsARateAndTheFirstSampleHasNothingToRateAgainst()
    {
        var sampler = new MachineSampler();

        var first = sampler.Sample();
        Check("this process is found by name", first.Processes.Any(p => p.Self));
        Check("and the first sample reports no CPU rather than zero",
            first.Processes.All(p => p.CpuPercent is null));

        // Enough elapsed time to clear the quarter-second floor, which exists so two samples
        // taken back to back cannot divide by very nearly nothing and report thousands.
        Thread.Sleep(350);

        var second = sampler.Sample();
        Check("the second reports a rate", second.Processes.Any(p => p.Self && p.CpuPercent is not null));
        Check("and it is a plausible one, not a division by nearly nothing",
            second.Processes.Where(p => p.Self).All(p => p.CpuPercent is >= 0 and < 100 * 64));

        Check("memory is read off the machine rather than off the heap",
            first.Memory.TotalBytes > 0 && first.Memory.AvailableBytes < first.Memory.TotalBytes);
    }

    /// <summary>
    /// The two rows of the machine panel that have a different source per platform, driven from
    /// data rather than from the host - so the Linux answers are checked on a machine that is
    /// not one. Both were "unknown" or plainly wrong off Windows until 2026-08-21.
    /// </summary>
    private static void TheHostsOwnNumbersAreReadPerPlatform()
    {
        // A real /proc/meminfo, abbreviated. The interesting line is MemAvailable: MemFree on a
        // box that has been up a while is nearly nothing because the page cache holds the rest,
        // so a panel reading it would warn about memory on every healthy NVR.
        var meminfo = MachineSampler.ParseMemInfo(
        [
            "MemTotal:       65787208 kB",
            "MemFree:          391284 kB",
            "MemAvailable:   52117440 kB",
            "Buffers:         1042132 kB",
            "SwapTotal:       8388604 kB"
        ]);

        Check("/proc/meminfo gives the size of the machine",
            meminfo.TotalBytes == 65787208L * 1024, $"{meminfo.TotalBytes}");

        Check("and what a process could actually get, not what is unused",
            meminfo.AvailableBytes == 52117440L * 1024, $"{meminfo.AvailableBytes}");

        // Older kernels have no MemAvailable at all. Unknown is the honest answer: substituting
        // MemFree understates it by the whole page cache.
        var old = MachineSampler.ParseMemInfo(["MemTotal:       65787208 kB", "MemFree:  391284 kB"]);
        Check("a kernel too old to report it says unknown rather than guessing",
            old.TotalBytes == 0 && old.AvailableBytes == 0);

        // Which volume the footage is on. Path.GetPathRoot answers "/" for everything on Linux,
        // so the panel marked the root filesystem however the footage volume was mounted.
        string[] mounts = ["/", "/boot", "/var", "/var/lib/opentrueview"];

        Check("the longest mount that contains the footage wins",
            MachineSampler.MountFor("/var/lib/opentrueview/footage", mounts) == "/var/lib/opentrueview",
            MachineSampler.MountFor("/var/lib/opentrueview/footage", mounts));

        Check("and not the root filesystem, which contains everything",
            MachineSampler.MountFor("/srv/footage", mounts) == "/",
            MachineSampler.MountFor("/srv/footage", mounts));

        // /var must not claim /variable-data. StartsWith alone would.
        Check("a mount point is a whole path component, not a prefix",
            MachineSampler.MountFor("/variable-data/footage", mounts) == "/",
            MachineSampler.MountFor("/variable-data/footage", mounts));

        Check("a mount point is itself", MachineSampler.MountFor("/var", mounts) == "/var");

        // The free-space floor that decides when retention deletes footage early. It used
        // GetPathRoot too, so on the first Debian VM a 984 GB footage disk at /srv/footage was
        // measured as the 32 GB system disk - and a filling system disk would have deleted clips.
        // Only meaningful where '/' is a rooted path, which is everywhere but Windows.
        if (!OperatingSystem.IsWindows())
        {
            Check("the free-space floor is measured on the footage volume, not the root",
                Retention.VolumeRoot("/srv/footage", ["/", "/boot", "/srv/footage"]) == "/srv/footage",
                Retention.VolumeRoot("/srv/footage", ["/", "/boot", "/srv/footage"]));

            Check("and footage with no mount of its own is on the root",
                Retention.VolumeRoot("/var/lib/opentrueview/footage", ["/", "/boot"]) == "/");
        }

        Check("nothing matching is null rather than the first thing tried",
            MachineSampler.MountFor(@"\\nas\share\footage", ["/", "/var"]) is null);

        // The same code answers the Windows case, which is why there is no drive-letter parsing
        // anywhere: a drive root ends in a separator and is therefore its own boundary.
        Check("a Windows drive root works through the same rule",
            MachineSampler.MountFor(@"V:\OpenTrueView", [@"C:\", @"V:\", @"W:\"]) == @"V:\");
    }

    // ------------------------------------------------------------------ the event log

    private static void WhatWasDoneAndByWhomSurvivesTheRoundTrip()
    {
        var path = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}.jsonl");

        try
        {
            var camera = new Actor("camera", "admin", "192.168.20.19");

            EventLog.Write(EventLog.SignedIn, camera, "camera", path: path);
            EventLog.Write(EventLog.HoldPlaced, camera, "cam-23/2026-08-20/clip.mp4", "claim 2026-114", path);
            EventLog.Write(EventLog.HoldReleased, camera, "cam-23/2026-08-20/clip.mp4", path: path);

            var all = EventLog.Read(path: path);

            Check("everything written comes back", all.Count == 3);

            Check("newest first, which is the order anybody reads a log in",
                all[0].Did == EventLog.HoldReleased && all[2].Did == EventLog.SignedIn);

            Check("who, what and why survive",
                all[1] is { Who: "camera", Role: "admin", From: "192.168.20.19" } &&
                all[1].What == "cam-23/2026-08-20/clip.mp4" && all[1].Note == "claim 2026-114");

            Check("a slug filters exactly", EventLog.Read(did: EventLog.HoldPlaced, path: path).Count == 1);
            Check("a name filters case-insensitively", EventLog.Read(who: "CAMERA", path: path).Count == 3);
            Check("and a name that did nothing yields nothing", EventLog.Read(who: "nobody", path: path).Count == 0);

            // The store is a directory listing away from being unreadable if one bad line stops
            // the parse. It must not: the entries either side of it are still evidence.
            File.AppendAllText(path, "{not json at all\n");
            EventLog.Write(EventLog.SignedOut, camera, "camera", path: path);

            Check("a corrupt line is skipped rather than ending the read",
                EventLog.Read(path: path).Count == 4);
        }
        finally
        {
            try { File.Delete(path); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// Standing at this machine is strictly more power than any account grants, so "the console
    /// did it" is a different fact from "an admin did it" - and a year from now nobody should have
    /// to infer it from an absent address column.
    /// </summary>
    private static void TheConsoleIsNotAnAccount()
    {
        var path = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}.jsonl");

        try
        {
            EventLog.Write(EventLog.AccountCreated, Actor.AtTheConsole(), "tester", path: path);
            EventLog.Write(EventLog.SignedIn, new Actor("tester", "viewer", "192.168.20.44"), "tester", path: path);

            var entries = EventLog.Read(path: path);

            Check("the console says so on its face", entries[1] is { Console: true, From: null });
            Check("and renders as itself", entries[1].Actor.EndsWith("(console)"));
            Check("an account over the network does not", entries[0] is { Console: false, From: "192.168.20.44" });
        }
        finally
        {
            try { File.Delete(path); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// A retention change made at the console is recorded, the same as one made on the settings
    /// page.
    ///
    /// <para><b>It was not, until 2026-08-23.</b> The settings page wrote <c>retention-changed</c>
    /// and <c>config set</c> wrote nothing, so lowering this site's clip retention from 30 days to
    /// 14 left no trace at all - found by making that change and then looking for it in
    /// <c>log</c>. Two surfaces, one fact, and only one of them recording it.</para>
    ///
    /// <para>It is the sharpest entry this log carries. The change is invisible until a sweep acts
    /// on it, what it then deletes does not come back, and the footage that would have answered
    /// "when was this shortened" is the footage it deleted.</para>
    /// </summary>
    private static void ARetentionChangeAtTheConsoleIsRecorded()
    {
        var path = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}.jsonl");

        static OpenTrueViewConfig With(int clips, int continuous, int floor) => new()
        {
            Storage = new StorageOptions
            {
                Root = "V:\\OpenTrueView",
                RetentionDays = clips,
                ContinuousRetentionDays = continuous,
                MinFreeGb = floor
            }
        };

        try
        {
            var thirty = With(30, 14, 20);

            // Nothing moved, so there is nothing to say. A log that records non-changes is a log
            // whose real entries are buried in them.
            SiteEvents.StorageChanged(Actor.AtTheConsole(),thirty, thirty, path);
            Check("an unchanged storage block records nothing", EventLog.Read(path: path).Count == 0);

            SiteEvents.StorageChanged(Actor.AtTheConsole(),thirty, With(14, 14, 20), path);

            var lowered = EventLog.Read(path: path);
            Check("lowering a clock at the console is recorded",
                lowered.Count == 1 && lowered[0].Did == EventLog.RetentionChanged,
                lowered.Count == 0 ? "nothing was written" : lowered[0].Did);

            // The direction is in the entry, so a reader a year later does not have to subtract
            // two numbers to find out whether this is the entry that explains missing footage.
            Check("and says it was lowered, which is the direction that destroys something",
                lowered[0].Note?.Contains("lowered") == true, lowered[0].Note ?? "(no note)");

            SiteEvents.StorageChanged(Actor.AtTheConsole(),With(14, 14, 20), With(30, 14, 20), path);
            Check("raising one is recorded without that warning",
                EventLog.Read(path: path)[0].Note?.Contains("lowered") == false);

            // The other half of Retention.Sweep. A higher floor sends the space pass after the
            // oldest footage regardless of age, which is the same consequence by another route -
            // and it had no warning at all until it was asked for explicitly.
            SiteEvents.StorageChanged(Actor.AtTheConsole(),With(30, 14, 20), With(30, 14, 40), path);
            Check("raising the free floor warns too, because the space pass takes the oldest",
                EventLog.Read(path: path)[0].Note?.Contains("space pass") == true,
                EventLog.Read(path: path)[0].Note ?? "(no note)");

            SiteEvents.StorageChanged(Actor.AtTheConsole(),With(30, 14, 40), With(30, 14, 10), path);
            Check("and lowering the floor does not, because that is the safe direction",
                EventLog.Read(path: path)[0].Note?.Contains("space pass") == false);

            SiteEvents.StorageChanged(Actor.AtTheConsole(),thirty, thirty with { Storage = thirty.Storage with { Root = "W:\\Other" } }, path);
            Check("moving the footage root is its own entry, never something to infer",
                EventLog.Read(path: path)[0].Did == EventLog.StorageRootMoved);
        }
        finally
        {
            try { File.Delete(path); } catch { /* best effort */ }
        }

        // And that 'config set' still CALLS it, which is the half that was actually broken. The
        // checks above pin what the method does; a method that does the right thing and is no
        // longer reached is exactly the bug this test exists for, and it would pass all of them.
        // So this drives the real command, through the real entry point, against a scratch site.
        var scratch = Path.Combine(Path.GetTempPath(), $"opentrueview-setlog-{Guid.NewGuid():N}");
        var previous = Environment.GetEnvironmentVariable("OPENTRUEVIEW_CONFIG");
        var stdout = Console.Out;

        try
        {
            Directory.CreateDirectory(scratch);
            Environment.SetEnvironmentVariable("OPENTRUEVIEW_CONFIG", Path.Combine(scratch, "opentrueview.json"));

            // No cameras, which is what 'config init' produces and what Validate is happy with -
            // a bare camera entry has no record stream URL and would be refused, and this check
            // is about the storage block rather than about the fleet.
            new OpenTrueViewConfig
            {
                Storage = new StorageOptions
                {
                    Root = Path.Combine(scratch, "footage"),
                    RetentionDays = 30,
                    ContinuousRetentionDays = 14,
                    MinFreeGb = 20
                }
            }.Save();

            // The command reports what it set; the self-test's own output is not the place for it.
            Console.SetOut(new StringWriter());
            // "config" included, because RunAsync is handed the whole argument list and reads the
            // verb out of it - rest[0] is "config" and rest[1] is the subcommand.
            var exit = ConfigCommands.RunAsync(["config", "set", "storage.retentionDays", "14"], CancellationToken.None)
                                     .GetAwaiter().GetResult();
            Console.SetOut(stdout);

            var written = EventLog.Read();

            Check("and 'config set' still reaches it, which is the wiring that was missing",
                exit == 0 && written.Count == 1 && written[0].Did == EventLog.RetentionChanged,
                $"exit {exit}, {written.Count} entr(y/ies)");

            Check("with the change itself in the entry, not just the fact that one happened",
                written.Count > 0 && written[0].Note?.Contains("30 -> 14") == true,
                written.Count > 0 ? written[0].Note ?? "(no note)" : "(nothing written)");
        }
        finally
        {
            Console.SetOut(stdout);
            Environment.SetEnvironmentVariable("OPENTRUEVIEW_CONFIG", previous);
            try { Directory.Delete(scratch, recursive: true); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// Removing a camera does not stop it being recorded, and both surfaces now say so.
    ///
    /// <para><b>Two decisions that are each correct and that compound.</b> The reload deliberately
    /// skips a plan whose camera has gone - adding and removing needs a restart, and half-applying
    /// it would be the worst of both - so the recorder keeps writing into that folder. And
    /// <c>Retention</c> only sweeps a directory whose camera is <b>configured</b>, which is what
    /// stops a tidied list deleting evidence. Together: a tree that grows and that nothing will
    /// ever expire, on a volume the drill says fills on day 15.</para>
    ///
    /// <para>The settings page said the opposite of the first half in as many words - its
    /// confirmation read "Recording stops." - and the console said nothing about either.</para>
    /// </summary>
    private static void RemovingACameraDoesNotStopItBeingRecorded()
    {
        var now = DateTimeOffset.UtcNow;
        var beat = new Heartbeat
        {
            Pid = 4242,
            At = now,
            LiveTunables = true,
            Cameras =
            [
                new HeartbeatCamera("cam-25", Clips: true, Watching: true, KeepingSubstream: false),
                new HeartbeatCamera("cam-26", Clips: true, Watching: true, KeepingSubstream: true)
            ]
        };

        var open = RemovalNotice.For("cam-25", beat, now);
        Check("a camera the running recorder still has open is reported, not passed over",
            open is { StillRecording: true, Pid: 4242 });

        Check("and which tier it is still writing is named, because 'recording' is two things",
            open.Writing is ["motion clips"], string.Join(" and ", open.Writing));

        Check("a camera keeping its substream names both tiers",
            RemovalNotice.For("cam-26", beat, now).Writing is ["motion clips", "substream segments"]);

        // The same three ways of not knowing that LiveNotice already rounds to silence, and for
        // the same reason: telling somebody to restart an NVR on a guess is the worse mistake.
        Check("a camera this recorder has no plan for says nothing",
            !RemovalNotice.For("cam-99", beat, now).StillRecording);
        Check("no recorder says nothing",
            !RemovalNotice.For("cam-25", null, now).StillRecording);
        Check("and a stale heartbeat says nothing, on the same sixty seconds as everything else",
            !RemovalNotice.For("cam-25", beat with { At = now.AddMinutes(-5) }, now).StillRecording);

        // The direction that matters. This notice is the one message in the product that says a
        // change is STILL in force rather than not yet, so it must never resolve to the ordinary
        // reassuring shape by accident.
        Check("nothing worth saying is a notice that is plainly not recording",
            !RemovalNotice.Nothing.StillRecording && RemovalNotice.Nothing.Writing.Count == 0);
    }

    /// <summary>
    /// The entries both surfaces can cause are written by one method each, and the console reaches
    /// them.
    ///
    /// <para><b>Why this exists.</b> Counting every slug in <see cref="EventLog"/> against the
    /// files that write it found five the settings page recorded and the console did not - camera
    /// added, removed, tuned, reordered, and the object detector configured. A site administered
    /// from the console, which is the only way a site can be administered before an account
    /// exists, left no trace of any of it. Same fault as <c>config set</c> not recording a
    /// retention change, found the day before and fixed for the storage keys alone; nobody swept
    /// the rest.</para>
    ///
    /// <para>Both halves are pinned apart, because they fail differently: what the writers say,
    /// and that the commands still reach them. A writer that is correct and no longer called is
    /// exactly the bug this exists for and would pass every check in the first half.</para>
    /// </summary>
    private static void WhatBothSurfacesDoToThisSiteIsWrittenDownOnce()
    {
        var path = Path.Combine(Path.GetTempPath(), $"opentrueview-audit-{Guid.NewGuid():N}.jsonl");
        var by = Actor.AtTheConsole();

        var cam = new CameraConfig
        {
            Id = "cam-32", Name = "GARAGE BAY 1", Host = "192.168.20.32",
            Username = "admin", Password = Secret.Plain("")
        };

        try
        {
            SiteEvents.CameraAdded(by, cam, updated: false, path);
            Check("adding a camera is recorded, under its own id",
                EventLog.Read(path: path) is [{ Did: EventLog.CameraAdded, What: "cam-32" }]);

            SiteEvents.CameraAdded(by, cam, updated: true, path);
            Check("and a re-add is the same slug, saying which of the two it was",
                EventLog.Read(path: path)[0].Note?.Contains("refreshed in place") == true,
                EventLog.Read(path: path)[0].Note ?? "(no note)");

            SiteEvents.CameraRemoved(by, cam, path);
            Check("removing one says the footage stops being expired, which is invisible on disk",
                EventLog.Read(path: path)[0] is { Did: EventLog.CameraRemoved } r
                && r.Note?.Contains("stops being expired") == true,
                EventLog.Read(path: path)[0].Note ?? "(no note)");

            // The one this found while being written. The settings page interpolated the plan -
            // a List<string> - straight into the note, so every entry it would ever have written
            // read a .NET type name where the change should be. Latent, because this site has
            // never used that panel, and permanent in the audit trail if it had.
            var tuned = new TuneReport("cam-32", "GARAGE BAY 1", TuneOutcome.Ignored)
            {
                Plan = ["keyframe interval 10 -> 6"],
                Wire = "1.70s average keyframe spacing"
            };

            SiteEvents.CameraTuned(by, tuned, path);
            var note = EventLog.Read(path: path)[0].Note ?? "";
            Check("a tuned camera records what was asked for, not the name of a collection type",
                note.Contains("keyframe interval 10 -> 6") && !note.Contains("System.Collections"), note);

            Check("and the outcome, because 'accepted but ignored' is the answer on six of fourteen",
                note.Contains("ignored") && note.Contains("on the wire"), note);

            SiteEvents.CamerasReordered(by, ["cam-32", "cam-25"], path);
            Check("a reorder records the whole order, which is what the entry will be asked for",
                EventLog.Read(path: path)[0].Note == "cam-32, cam-25");

            // A rescan that moved a stored profile is recorded, and one that moved nothing is
            // not. Found 2026-08-24, hours after a rescan carried this site's first encoder
            // change (OFFICE 1, H265 -> H264) into the live config in silence - a sixth silent
            // console verb, invisible to the slug sweep above because no slug existed to count.
            var h265 = cam with
            {
                Record = new ProfileRef { Codec = "H265", Width = 4096, Height = 1944, Fps = 20, GovLength = 20 },
                View = new ProfileRef { Codec = "H265", Width = 1024, Height = 480, Fps = 20, GovLength = 50 }
            };

            var entriesBefore = EventLog.Read(path: path).Count;
            SiteEvents.CameraRescanned(by, h265, h265, path);
            Check("a rescan that moved nothing writes nothing - fourteen no-ops a run is a log nobody reads",
                EventLog.Read(path: path).Count == entriesBefore);

            SiteEvents.CameraRescanned(by, h265,
                h265 with { Record = h265.Record! with { Codec = "H264" } }, path);
            var rescanned = EventLog.Read(path: path)[0];
            Check("a rescan that moved the record profile is recorded, with both sides of the change",
                rescanned is { Did: EventLog.CameraRescanned, What: "cam-32" }
                && rescanned.Note?.Contains("H265") == true && rescanned.Note.Contains("H264"),
                rescanned.Note ?? "(no note)");

            // The half the console's own tally used to ignore, and exactly half of what this
            // site's rescan carried: a substream change moves what the wall decodes and what
            // the detectors are shown.
            SiteEvents.CameraRescanned(by, h265,
                h265 with { View = new ProfileRef { Codec = "H264", Width = 768, Height = 360, Fps = 20, GovLength = 20 } }, path);
            Check("and a substream-only change is an entry too - it moves what the wall and detector see",
                EventLog.Read(path: path)[0].Note?.Contains("view") == true
                && EventLog.Read(path: path)[0].Note?.Contains("768x360") == true,
                EventLog.Read(path: path)[0].Note ?? "(no note)");

            var ai = new AiOptions { Command = "python.exe", Classes = ["person", "car"] };
            SiteEvents.AiChanged(by, null, ai, path);
            Check("configuring the object tier records the classes it will look for",
                EventLog.Read(path: path)[0] is { Did: EventLog.AiChanged, What: "python.exe" } a
                && a.Note?.Contains("person, car") == true,
                EventLog.Read(path: path)[0].Note ?? "(no note)");

            SiteEvents.AiChanged(by, ai, null, path);
            Check("and switching it off is recorded too - what is left in the file is an absence",
                EventLog.Read(path: path)[0].Note?.Contains("switched off") == true);

            // A token is a standing credential that works at three in the morning with nobody
            // signed in, so who issued it and capped at what is unanswerable anywhere else - the
            // token itself is never stored. The revocation carries what it undid, same rule as a
            // hold release: written before the revoking destroys it.
            var issued = new ApiToken
            {
                Label = "home-assistant", Role = UserRole.Operator,
                Created = DateTimeOffset.Now, CreatedBy = "camera"
            };

            SiteEvents.TokenIssued(by, "camera", issued, path);
            Check("issuing a token records the label and the cap, and never a token",
                EventLog.Read(path: path)[0] is { Did: EventLog.TokenIssued, What: "camera" } ti
                && ti.Note?.Contains("'home-assistant'") == true && ti.Note.Contains("operator")
                && !ti.Note.Contains(Users.TokenPrefix),
                EventLog.Read(path: path)[0].Note ?? "(no note)");

            SiteEvents.TokenRevoked(by, "camera", issued, path);
            Check("and revoking one records what it undid - who issued it, and when",
                EventLog.Read(path: path)[0] is { Did: EventLog.TokenRevoked } tr
                && tr.Note?.Contains("by camera") == true
                && tr.Note.Contains(issued.Created.LocalDateTime.ToString("yyyy-MM-dd")),
                EventLog.Read(path: path)[0].Note ?? "(no note)");

            // Disabling was silent on BOTH surfaces until 2026-08-24, which is why the sweep above
            // could not find it: that sweep counted slugs against the files that write them, and
            // symmetric silence has no asymmetry to count. It meets this log's own criterion more
            // sharply than the removal beside it does - see below.
            SiteEvents.CameraInService(by, cam with { Enabled = false }, path);
            var offNote = EventLog.Read(path: path)[0].Note ?? "";
            Check("taking a camera out of service is recorded, under its own slug",
                EventLog.Read(path: path)[0] is { Did: EventLog.CameraDisabled, What: "cam-32" });

            // The half that makes this entry worth keeping, and the opposite of the removal note
            // four checks up. A removed camera's tree stops being swept and sits there for ever;
            // a disabled one is still configured, so retention keeps expiring footage nothing
            // will replace - and one retention period later this line is the only thing on the
            // site that says the camera was ever recording.
            Check("and says its footage keeps expiring, which is the reverse of what a removal does",
                offNote.Contains("goes on being expired") && !offNote.Contains("stops being expired"),
                offNote);

            // It must not claim recording stopped. A running recorder builds its plans once and
            // goes on recording a camera that has just been disabled, exactly as it goes on
            // recording one that has just been removed - and the settings page asserting that
            // reverse in a confirmation dialog is the fault found the day before this.
            Check("and never that recording stopped, because a running recorder carries on",
                !offNote.Contains("recording stops") && !offNote.Contains("stopped"), offNote);

            SiteEvents.CameraInService(by, cam with { Enabled = true }, path);
            Check("putting it back is its own slug, because that is the question somebody filters on",
                EventLog.Read(path: path)[0] is { Did: EventLog.CameraEnabled, What: "cam-32" });

            // The export note lived twice - verbatim in the page and the CLI - until 2026-08-24,
            // which is one drift away from the two surfaces describing one export two ways. The
            // splice clause is the half that matters: an export acknowledged across gaps must
            // say so in the audit trail, because the file itself is what leaves the building.
            var spliced = new ExportPlan
            {
                Camera = "cam-32",
                From = DateTimeOffset.Parse("2026-08-20T03:36:00Z"),
                To = DateTimeOffset.Parse("2026-08-20T04:16:00Z"),
                Gaps = [new ExportGap(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddSeconds(5))]
            };
            SiteEvents.Exported(by, spliced,
                new ExportResult { Seconds = 545.6, Bytes = 27_000_000, Mode = ExportMode.Copy },
                reason: "claim 2026-114", path);
            var exported = EventLog.Read(path: path)[0];

            Check("an export across a gap says SPLICED in the log, whichever surface took it",
                exported is { Did: EventLog.Exported, What: "cam-32" }
                && exported.Note?.Contains("SPLICED across 1 gap(s)") == true
                && exported.Note.Contains("claim 2026-114"),
                exported.Note ?? "(no note)");
        }
        finally
        {
            try { File.Delete(path); } catch { /* best effort */ }
        }

        // ---- and that the commands still reach them --------------------------------------
        //
        // Driven through the real entry point against a scratch site, for the reason the retention
        // check above gives: every assertion in the first half passes just as happily against a
        // writer nothing calls, which is precisely the state all five of these were in.
        var scratch = Path.Combine(Path.GetTempPath(), $"opentrueview-rm-{Guid.NewGuid():N}");
        var previous = Environment.GetEnvironmentVariable("OPENTRUEVIEW_CONFIG");
        var stdout = Console.Out;

        try
        {
            Directory.CreateDirectory(scratch);
            Environment.SetEnvironmentVariable("OPENTRUEVIEW_CONFIG", Path.Combine(scratch, "opentrueview.json"));

            var site = new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = Path.Combine(scratch, "footage") }
            };
            site.Cameras.Add(cam);
            site.Cameras.Add(cam with { Id = "cam-25", Name = "SIDE PARKING", Host = "192.168.20.25" });
            site.Save();

            Console.SetOut(new StringWriter());
            var moved = ConfigCommands.RunAsync(["config", "order", "cam-25", "1"], CancellationToken.None)
                                      .GetAwaiter().GetResult();

            // Both console spellings of one edit, because until 2026-08-24 they disagreed: the
            // 'config set' path warned about a running recorder and the dedicated verb did not.
            // Driven in this order deliberately - the repeat in the middle is what pins the guard.
            var off = ConfigCommands.RunAsync(["config", "disable", "cam-25"], CancellationToken.None)
                                    .GetAwaiter().GetResult();
            var again = ConfigCommands.RunAsync(["config", "disable", "cam-25"], CancellationToken.None)
                                      .GetAwaiter().GetResult();
            var on = ConfigCommands.RunAsync(["config", "set", "cam-25", "enabled", "true"], CancellationToken.None)
                                   .GetAwaiter().GetResult();

            var removed = ConfigCommands.RunAsync(["config", "remove", "cam-32"], CancellationToken.None)
                                        .GetAwaiter().GetResult();
            Console.SetOut(stdout);

            var written = EventLog.Read();

            Check("'config order' reaches it, which the settings page has always done and it never did",
                moved == 0 && written.Any(e => e.Did == EventLog.CamerasReordered),
                $"exit {moved}, {written.Count} entr(y/ies)");

            Check("and so does 'config remove'",
                removed == 0 && written.Any(e => e.Did == EventLog.CameraRemoved && e.What == "cam-32"),
                $"exit {removed}, {string.Join(", ", written.Select(e => e.Did))}");

            Check("'config disable' reaches it, and it was silent on every surface until it did",
                off == 0 && written.Any(e => e.Did == EventLog.CameraDisabled && e.What == "cam-25"),
                $"exit {off}, {string.Join(", ", written.Select(e => e.Did))}");

            // The guard, driven rather than reasoned about. Disabling something already disabled
            // is not a thing that was done to this site, and a log that says it twice is one
            // somebody learns to skim - which is the whole reason this log records so little.
            Check("disabling an already-disabled camera writes nothing the second time",
                again == 0 && written.Count(e => e.Did == EventLog.CameraDisabled) == 1,
                $"exit {again}, {written.Count(e => e.Did == EventLog.CameraDisabled)} entr(y/ies)");

            // The other spelling of the same edit, on the same surface. Two paths, one writer -
            // and this is the pair most likely to drift, being four lines apart in one file.
            Check("and so does the other spelling, 'config set <camera> enabled'",
                on == 0 && written.Any(e => e.Did == EventLog.CameraEnabled && e.What == "cam-25"),
                $"exit {on}, {string.Join(", ", written.Select(e => e.Did))}");

            // At the console rather than by an account, which is a different fact and not a
            // missing one - standing at this machine is strictly more power than any role grants.
            Check("recorded as the console, not as an absent account",
                written.All(e => e.Console));
        }
        finally
        {
            Console.SetOut(stdout);
            Environment.SetEnvironmentVariable("OPENTRUEVIEW_CONFIG", previous);
            try { Directory.Delete(scratch, recursive: true); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// An audit trail that can refuse the action it is auditing is worse than none at all:
    /// releasing a hold must not fail because a log file could not be opened.
    /// </summary>
    private static void ALogCannotBeBrokenByTheThingItIsLogging()
    {
        // A path that cannot be a file, because a directory of that name is in the way.
        var blocked = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");
        Directory.CreateDirectory(blocked);

        try
        {
            Check("an unwritable log reports failure rather than throwing",
                !EventLog.Write(EventLog.HoldReleased, Actor.System, "cam-23/x.mp4", path: blocked));

            Check("and reading one that is not there is empty rather than an error",
                EventLog.Read(path: Path.Combine(blocked, "nothing-here.jsonl")).Count == 0);
        }
        finally
        {
            try { Directory.Delete(blocked, true); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// The log is read by administrators and copied into tickets, so nothing that could be a
    /// credential may reach it. There is no field for one - the check is that the endpoints which
    /// handle secrets pass a description rather than a value, which is what these two stand in for.
    /// </summary>
    private static void NothingSecretEverReachesTheLog()
    {
        var path = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}.jsonl");
        const string password = "an-administrators-passphrase";

        try
        {
            // What the sign-in endpoint writes: the name as typed and the outcome, never the
            // password.
            //
            // The outcome *does* say whether the name existed, which the response deliberately
            // never does - and that is safe here for one specific reason rather than by
            // oversight: this log is admin-only, and an administrator can already list every
            // account. Nothing is revealed that /api/users does not already hand over, and the
            // distinction is exactly what separates "somebody is guessing at usernames" from
            // "somebody is guessing at this person's password", which are different situations
            // with different responses.
            EventLog.Write(EventLog.SignInRefused, new Actor("camera", null, "192.168.20.44"),
                "camera", SignInOutcome.WrongPassword.ToString().ToLowerInvariant(), path);

            // What the camera-password endpoint writes: how the secret is held, not what it is.
            EventLog.Write(EventLog.CameraPasswordSet, Actor.AtTheConsole(), "cam-22",
                Secret.Plain(password).Describe(), path);

            var text = File.ReadAllText(path);

            Check("no password reaches the file", !text.Contains(password));

            Check("a refused sign-in records the outcome, which an admin may already know",
                EventLog.Read(did: EventLog.SignInRefused, path: path) is [{ Note: "wrongpassword" }]);

            Check("a camera password records how it is held, not the value",
                EventLog.Read(did: EventLog.CameraPasswordSet, path: path)[0].Note is { Length: > 0 } held &&
                !held.Contains(password));
        }
        finally
        {
            try { File.Delete(path); } catch { /* best effort */ }
        }
    }

    // ------------------------------------------------------------------ the web certificate

    /// <summary>
    /// A certificate has to name the host the way it was <i>typed</i>, which on a property network
    /// is a bare IP address - and an address has to go in as an IP entry rather than a DNS one or
    /// no browser matches it. The failure is a name-mismatch error that reads exactly like the
    /// self-signed warning, so it would be attributed to the self-signing and left alone.
    /// </summary>
    private static void ACertificateNamesEveryWayThisMachineIsReached()
    {
        var path = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}.pfx");

        try
        {
            using var cert = WebCertificate.Create(
                ["localhost", "127.0.0.1", "::1", "nvr.example"], say: null, path);

            var names = WebCertificate.NamesIn(cert);

            foreach (var wanted in new[] { "localhost", "127.0.0.1", "::1", "nvr.example" })
                Check($"the certificate answers to {wanted}",
                    names.Contains(wanted, StringComparer.OrdinalIgnoreCase));

            Check("it is a server certificate, which Chrome refuses outright without",
                cert.Extensions.OfType<System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension>()
                    .Any(e => e.EnhancedKeyUsages.Cast<System.Security.Cryptography.Oid>()
                        .Any(o => o.Value == "1.3.6.1.5.5.7.3.1")));

            Check("it has a private key, or it cannot serve anything", cert.HasPrivateKey);

            Check("it is valid now, with slack for a clock that has not synchronised yet",
                cert.NotBefore < DateTime.Now && cert.NotAfter > DateTime.Now.AddYears(1));
        }
        finally
        {
            try { File.Delete(path); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// The fingerprint is the entire value of a self-signed certificate: it is what somebody
    /// compares against the browser to turn "nobody vouched for this" into "I did". A certificate
    /// that is silently remade on every start-up makes that comparison meaningless, and looks
    /// exactly like a man-in-the-middle to anyone who checked it yesterday.
    ///
    /// <para>This is not hypothetical - it was the behaviour when this was written. Windows renders
    /// <c>::1</c> back out of a certificate fully expanded, so the "does it still cover this
    /// machine" test failed on every run. Caught by generating one and reading it back, which is
    /// the only way it could have been.</para>
    /// </summary>
    private static void TheFingerprintDoesNotChangeUnderneathSomebodyWhoCheckedIt()
    {
        var path = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}.pfx");

        try
        {
            string first;
            using (var made = WebCertificate.Ensure(say: null, path: path))
                first = WebCertificate.Fingerprint(made);

            for (var attempt = 1; attempt <= 3; attempt++)
            {
                using var again = WebCertificate.Ensure(say: null, path: path);
                Check($"start-up {attempt} serves the same certificate",
                    WebCertificate.Fingerprint(again) == first);
            }

            Check("an expanded IPv6 name is the same name as the short one",
                WebCertificate.Canonical("0000:0000:0000:0000:0000:0000:0000:0001") == "::1");

            Check("and a host name is left exactly as it is",
                WebCertificate.Canonical("nvr.example") == "nvr.example");
        }
        finally
        {
            try { File.Delete(path); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// A name this machine gains is said and NOT acted on. The opposite was the rule until
    /// 2026-12-18, when the first restart after Tailscale was installed replaced this site's
    /// certificate and broke the phone paired that afternoon - which checks the pinned fingerprint
    /// and never the name, so the new certificate bought nothing.
    /// </summary>
    private static void ACertificateIsKeptWhenThisMachineGainsAName()
    {
        var path = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}.pfx");

        try
        {
            string before;
            using (var made = WebCertificate.Create(["localhost"], say: null, path))
                before = WebCertificate.Fingerprint(made);

            var said = new List<string>();
            using var after = WebCertificate.Ensure(say: said.Add, path: path);

            Check("a certificate that does not name every address this machine has is kept",
                WebCertificate.Fingerprint(after) == before);

            Check("and the names it lacks are said, with the way to name them on purpose",
                said.Count == 1 && said[0].Contains("does not name") && said[0].Contains("cert --new"),
                said.FirstOrDefault());
        }
        finally
        {
            try { File.Delete(path); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// A key wrapped to a different machine is unreadable here and there is nothing to recover.
    /// Throwing would let a stale file decide the site cannot have encryption at all, which is
    /// the wrong way to fail: the remedy is a new certificate and it costs a second.
    /// </summary>
    private static void AnUnreadableCertificateIsReplacedRatherThanFatal()
    {
        var path = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}.pfx");
        var before = EventLog.Read(days: 1, did: EventLog.CertificateReplaced).Count;

        try
        {
            File.WriteAllBytes(path, "this is not a certificate"u8.ToArray());

            Check("an unreadable certificate reads as absent, not as an error",
                WebCertificate.Load(path) is null);

            using var made = WebCertificate.Ensure(say: null, path: path);
            Check("and one is made in its place", made.HasPrivateKey);

            // Found by running the self-test and then reading the live site's log: every
            // certificate this file makes was being recorded in C:\ProgramData as though the site
            // had replaced its own, forty entries per run. A test writing into the production
            // audit trail is a worse fault than any it was checking for.
            Check("and making one over here does not write into the site's own event log",
                EventLog.Read(days: 1, did: EventLog.CertificateReplaced).Count == before);
        }
        finally
        {
            try { File.Delete(path); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// What a password has to clear. The fleet is the argument for the shape of this: one of its
    /// own cameras is on <c>123456</c>, and a character-class puzzle that yields <c>Passw0rd!</c>
    /// would not have prevented that.
    /// </summary>
    private static void WeakPasswordsAndAmbiguousNamesAreRefused()
    {
        Check("a short password is refused", Users.ValidatePassword("hunter2").Count > 0);
        Check("an obvious one is refused however long",
            Users.ValidatePassword("mypasswordisgood").Count > 0);
        Check("a password containing the username is refused",
            Users.ValidatePassword("camera-camera-camera", "camera").Count > 0);

        // A two- or three-letter name appears inside ordinary words, and the shorter rule turned
        // down a perfectly good passphrase for the account "val".
        Check("but a short username does not ban half the dictionary",
            Users.ValidatePassword("vals-own-passphrase", "val").Count == 0);

        Check("an ordinary passphrase is accepted",
            Users.ValidatePassword("a-viewers-passphrase", "val").Count == 0);

        Check("a blank username is refused", Users.ValidateName("").Count > 0);
        Check("and one that is only spaces", Users.ValidateName("   ").Count > 0);
        Check("a name with a quote in it is refused", Users.ValidateName("va\"l").Count > 0);
        Check("an ordinary one is not", Users.ValidateName("val.smith").Count == 0);
    }

    /// <summary>
    /// Two accounts differing only in case would be a way to be signed in as somebody else without
    /// anyone noticing, so the store treats them as one.
    /// </summary>
    private static void NamesThatDifferOnlyInCaseAreTheSameAccount()
    {
        var users = new Users()
            .With(Account("val", "a-viewers-passphrase", UserRole.Viewer))
            .With(Account("VAL", "a-different-passphrase", UserRole.Admin));

        Check("adding 'VAL' replaces 'val' rather than shadowing it", users.Accounts.Count == 1);
        Check("and the second one is what is stored", users.Find("val")?.Role == UserRole.Admin);
        Check("removing by a different case still removes it", users.Without("VaL").Accounts.Count == 0);
    }

    // ------------------------------------------------------------------ the RTP clock

    /// <summary>
    /// A camera whose clock runs must be left completely alone. This is the direction that matters
    /// most: substituting arrival time on a healthy stream would put jitter into every file the
    /// recorder writes, which is the thing the RTP-timestamp rule exists to prevent.
    /// </summary>
    private static void AWorkingRtpClockIsNeverTouched()
    {
        var now = new DateTimeOffset(2026, 8, 20, 12, 0, 0, TimeSpan.Zero);
        var repair = new RtpClockRepair(90000);

        uint rtp = 1_000_000;

        for (var i = 0; i < 200; i++)
        {
            // 4 fps, the slowest camera on this fleet, with arrival jitter either side of it.
            now += TimeSpan.FromMilliseconds(250 + (i % 5 - 2) * 12);
            rtp += 22_500;

            var frame = new EncodedFrame([1], i % 16 == 0, now, rtp);

            if (repair.Correct(frame).RtpTimestamp != rtp)
            {
                Check("a camera whose clock runs is left alone", false, $"frame {i}");
                return;
            }
        }

        Check("a camera whose clock runs is left alone", !repair.Substituting);
        Check("and none of its frames are re-timed", repair.Substituted == 0);
    }

    /// <summary>
    /// The fault itself, replayed: cam-20 sent 86 frames over 21.79s without advancing its
    /// timestamp once, at a perfect 4 fps. Every other number about that stream was correct.
    /// </summary>
    private static void AStoppedRtpClockIsCaughtAndReplaced()
    {
        var now = new DateTimeOffset(2026, 8, 20, 12, 0, 0, TimeSpan.Zero);
        var repair = new RtpClockRepair(90000);
        var said = new List<string>();
        repair.Log += said.Add;

        const uint frozen = 3_141_592;
        var output = new List<EncodedFrame>();

        for (var i = 0; i < 86; i++)
        {
            now += TimeSpan.FromMilliseconds(250);
            output.Add(repair.Correct(new EncodedFrame([1], i % 16 == 0, now, frozen)));
        }

        Check("a stopped clock is caught", repair.Substituting);
        Check("and it is said out loud, once", said.Count == 1, $"{said.Count} message(s)");
        Check("naming the camera's clock as the fault",
            said.FirstOrDefault()?.Contains("power cycle") == true);

        // Including the frames that went through while it was still deciding. Those are the first
        // frames of the file, and leaving them frozen gave the first fragment 2.8-second samples
        // and a timeline that then jumped backwards.
        var steps = output.Zip(output.Skip(1), (a, b) => (long)b.RtpTimestamp - a.RtpTimestamp).ToList();

        Check("every frame advances the clock, including while the verdict was pending",
            steps.All(s => s > 0), $"{steps.Count(s => s <= 0)} did not");

        // 250 ms at 90 kHz is 22,500 ticks. Arrival time is not exact, which is the price - but it
        // has to be close, or the file plays at the wrong speed.
        Check("at about the rate the frames actually arrived",
            steps.All(s => Math.Abs(s - 22_500) <= 2), $"{steps.Min()}-{steps.Max()} ticks");

        Check("and the substitution is counted for the run summary",
            repair.Substituted > 0 && repair.Summary() is not null, $"{repair.Substituted}");
    }

    /// <summary>
    /// A clock that stops an hour in must continue from where it stopped, not restart. Timestamps
    /// that jumped backwards mid-segment would be worse than the fault being repaired.
    /// </summary>
    private static void ASubstitutedClockContinuesFromWhereTheCameraLeftOff()
    {
        var now = new DateTimeOffset(2026, 8, 20, 12, 0, 0, TimeSpan.Zero);
        var repair = new RtpClockRepair(90000);

        uint rtp = 500_000;
        var all = new List<EncodedFrame>();

        // An hour of healthy running, then the clock stops dead.
        for (var i = 0; i < 100; i++)
        {
            now += TimeSpan.FromMilliseconds(250);
            rtp += 22_500;
            all.Add(repair.Correct(new EncodedFrame([1], false, now, rtp)));
        }

        var lastReal = rtp;

        for (var i = 0; i < 60; i++)
        {
            now += TimeSpan.FromMilliseconds(250);
            all.Add(repair.Correct(new EncodedFrame([1], false, now, lastReal)));
        }

        Check("the stall is caught even after a long healthy run", repair.Substituting);

        var steps = all.Zip(all.Skip(1), (a, b) => (long)b.RtpTimestamp - a.RtpTimestamp).ToList();

        Check("no frame in the whole run goes backwards",
            steps.All(s => s >= 0), $"{steps.Count(s => s < 0)} did");

        Check("and the substituted clock carries on from the camera's last real timestamp",
            all[^1].RtpTimestamp > lastReal, $"{all[^1].RtpTimestamp} vs {lastReal}");
    }

    /// <summary>
    /// RTP timestamps are 32-bit and wrap after about thirteen hours at 90 kHz, so an overnight
    /// run crosses one. Read as a signed number that looks like the clock jumping two billion
    /// ticks backwards, which would condemn every camera on the fleet in the small hours - and
    /// nothing had ever tested it, because no run had lasted long enough to find out.
    /// </summary>
    private static void TheThirteenHourTimestampWrapIsNotAStoppedClock()
    {
        var now = new DateTimeOffset(2026, 8, 20, 12, 0, 0, TimeSpan.Zero);
        var repair = new RtpClockRepair(90000);

        // Start close enough to the top that 40 frames at 4 fps carry it over.
        var rtp = uint.MaxValue - 22_500u * 20;
        var output = new List<EncodedFrame>();

        for (var i = 0; i < 40; i++)
        {
            now += TimeSpan.FromMilliseconds(250);
            rtp = unchecked(rtp + 22_500u);
            output.Add(repair.Correct(new EncodedFrame([1], false, now, rtp)));
        }

        Check("a camera is not condemned for wrapping its 32-bit timestamp", !repair.Substituting);
        Check("and no frame is re-timed because of it", repair.Substituted == 0);

        // Wrapped, so the raw values are passed straight through - including the one that is
        // numerically smaller than its predecessor. That is correct: the writer does the same
        // unsigned arithmetic, and a clock this "corrected" would be wrong by thirteen hours.
        Check("the wrap actually happened in this test",
            output.Zip(output.Skip(1)).Any(p => p.Second.RtpTimestamp < p.First.RtpTimestamp));

        Check("every step is one frame forward, read the way RTP means it",
            output.Zip(output.Skip(1))
                  .All(p => unchecked(p.Second.RtpTimestamp - p.First.RtpTimestamp) == 22_500u));
    }

    /// <summary>
    /// One glitch is not a stopped clock. Condemning a camera on a hiccup would mean recording the
    /// rest of the night from arrival time for no reason.
    /// </summary>
    private static void ABriefStutterIsNotAStoppedClock()
    {
        var now = new DateTimeOffset(2026, 8, 20, 12, 0, 0, TimeSpan.Zero);
        var repair = new RtpClockRepair(90000);

        uint rtp = 700_000;

        for (var round = 0; round < 5; round++)
        {
            // A few repeated timestamps, well short of the threshold, then recovery.
            for (var i = 0; i < RtpClockRepair.StalledFrames - 2; i++)
            {
                now += TimeSpan.FromMilliseconds(250);
                repair.Correct(new EncodedFrame([1], false, now, rtp));
            }

            now += TimeSpan.FromMilliseconds(250);
            rtp += 22_500;
            repair.Correct(new EncodedFrame([1], false, now, rtp));
        }

        Check("a repeated timestamp that recovers is not a stopped clock", !repair.Substituting);
        Check("and the run summary has nothing to report", repair.Summary() is null);

        // The camera is not condemned, but the individual repeated timestamps are still corrected:
        // two assembled frames sharing one is wrong however briefly it happens, and a zero-duration
        // sample is the fault this exists to prevent.
        var out2 = new List<EncodedFrame>();
        var again = new RtpClockRepair(90000);
        uint t = 900_000;

        for (var i = 0; i < 40; i++)
        {
            now += TimeSpan.FromMilliseconds(250);
            if (i % 4 != 0) t += 22_500;                // every fourth frame repeats the last one
            out2.Add(again.Correct(new EncodedFrame([1], false, now, t)));
        }

        var steps2 = out2.Zip(out2.Skip(1), (a, b) => (long)b.RtpTimestamp - a.RtpTimestamp).ToList();

        Check("but a repeated timestamp is still nudged, so no sample has zero duration",
            steps2.All(s => s > 0), $"{steps2.Count(s => s <= 0)} did not advance");
        Check("and that alone does not condemn the camera", !again.Substituting);
    }

    // ------------------------------------------------------------------ parameter sets

    /// <summary>
    /// The real SPS <c>cam-17</c> sends, taken off a recorded segment. The first 41 bytes are
    /// constant; the last three vary every time and are a trailer a decoder ignores.
    /// </summary>
    private static byte[] Cam17Sps(int nth)
    {
        const string common =
            "4201010160000003000003000003000003005aa00200807858dae49326b96700800001f48000271a04";

        // The observed tails, in the order they came off the wire.
        var tails = new[] { "", "c91b03", "c9a003", "4cf503", "c8c103", "72f503", "44ec03", "ad9b03" };

        return Convert.FromHexString(common + tails[nth % tails.Length]);
    }

    /// <summary>
    /// A camera that varies its parameter sets must not make the recorder grow for ever.
    ///
    /// <para>This is the fault that buried <c>cam-17</c>: every SPS looked new because they differ
    /// by two trailing bytes, the collection was kept whole, and the whole of it was prepended to
    /// every keyframe. Growth is quadratic in run length, so a short test cannot see it - which is
    /// why this drives an hour's worth of keyframes through it rather than a handful.</para>
    /// </summary>
    private static void AVaryingParameterSetDoesNotAccumulate()
    {
        Check("cam-17's SPS all carry the same id",
            Enumerable.Range(0, 8).Select(n => SpsReader.ParameterSetId(Cam17Sps(n), hevc: true))
                      .Distinct().Count() == 1,
            $"{SpsReader.ParameterSetId(Cam17Sps(0), hevc: true)}");

        Check("even though no two of them are the same bytes",
            Enumerable.Range(0, 8).Select(n => Convert.ToHexString(Cam17Sps(n))).Distinct().Count() == 8);

        var d = new H265Depacketiser();

        // 3600 keyframes is an hour at one a second, which is what this fleet's GOP is tuned to.
        for (var i = 0; i < 3600; i++) d.SeedParameterSets([Cam17Sps(i)]);

        Check("an hour of them leaves exactly one SPS, not thousands",
            d.ParameterSets.Count == 1, $"{d.ParameterSets.Count}");

        Check("and it is the most recent one",
            d.ParameterSets[0].AsSpan().SequenceEqual(Cam17Sps(3599)));

        // The ordinary case must be untouched: distinct parameter sets are still all kept.
        var normal = new H265Depacketiser();
        normal.SeedParameterSets([
            Convert.FromHexString("40010c01ffff016000000300000300000300005dac59"),   // VPS
            Cam17Sps(0),                                                             // SPS
            Convert.FromHexString("4401c0f2f03c90")                                  // PPS
        ]);

        Check("a VPS, an SPS and a PPS are three different things and all are kept",
            normal.ParameterSets.Count == 3, $"{normal.ParameterSets.Count}");

        // Repeating them, as every camera does on every keyframe, must change nothing.
        for (var i = 0; i < 100; i++)
            normal.SeedParameterSets([
                Convert.FromHexString("40010c01ffff016000000300000300000300005dac59"),
                Cam17Sps(i),
                Convert.FromHexString("4401c0f2f03c90")
            ]);

        Check("repeating them on every keyframe still leaves three",
            normal.ParameterSets.Count == 3, $"{normal.ParameterSets.Count}");

        // H.264 is the other half of the fleet and must behave the same way.
        // cam-20's real parameter sets, off a recorded segment.
        var avc = new H264Depacketiser();
        var avcSps = Convert.FromHexString("6742001ef405016c80");
        var avcPps = Convert.FromHexString("68ce3c80");

        for (var i = 0; i < 500; i++) avc.SeedParameterSets([avcSps, avcPps]);

        Check("H.264 keeps one SPS and one PPS however often they repeat",
            avc.ParameterSets.Count == 2, $"{avc.ParameterSets.Count}");

        // A parameter set whose id cannot be read is kept rather than dropped - losing one costs
        // footage. That is the right call and it is also a way back to unbounded growth, so the
        // ceiling is what stops it. Two-byte PPS NALs are too short for an id to be read out of.
        var junk = new H265Depacketiser();
        for (var i = 0; i < 256; i++) junk.SeedParameterSets([Convert.FromHexString($"44{i:x2}")]);

        Check("a parameter set whose id will not parse is still kept",
            junk.ParameterSets.Count > 1, $"{junk.ParameterSets.Count}");

        Check("but the collection is capped rather than growing without bound",
            junk.ParameterSets.Count == 32, $"{junk.ParameterSets.Count}");

        Check("and it is the most recent ones that survive",
            junk.ParameterSets[^1].AsSpan().SequenceEqual(Convert.FromHexString("44ff")));
    }

    // ------------------------------------------------------------------ export

    private static ExportPiece Piece(string when, double seconds) =>
        new("x.mp4", DateTimeOffset.Parse($"2026-08-20T{when}-07:00"), seconds, 1000);

    /// <summary>
    /// The one thing an evidence export must never do is close a gap up quietly. Concatenation
    /// splices whatever it is given into one continuous-looking stream, so time nobody recorded
    /// becomes an invisible cut that reads as time in which nothing happened.
    /// </summary>
    private static void AGapIsNeverClosedUpQuietly()
    {
        var from = DateTimeOffset.Parse("2026-08-20T10:00:00-07:00");
        var to = DateTimeOffset.Parse("2026-08-20T10:20:00-07:00");

        var continuous = new List<ExportPiece>
        {
            Piece("10:00:00", 300), Piece("10:05:00", 300),
            Piece("10:10:00", 300), Piece("10:15:00", 300)
        };

        Check("segments that run end to end have no gaps",
            Export.GapsIn(continuous, from, to).Count == 0);

        var missing = new List<ExportPiece> { Piece("10:00:00", 300), Piece("10:12:00", 480) };
        var gaps = Export.GapsIn(missing, from, to);

        Check("a camera that was down shows up as a gap", gaps.Count == 1, $"{gaps.Count}");
        Check("and it is the right seven minutes",
            Math.Abs(gaps[0].Seconds - 420) < 0.01, $"{gaps[0].Seconds}s");

        // The window's own edges count. Footage that starts late or stops early is time the
        // export does not cover, and the requester asked for it.
        var late = Export.GapsIn([Piece("10:05:00", 300)], from, to);

        Check("footage starting after the window opens is a gap", late.Count == 2, $"{late.Count}");
        Check("the first runs from the start of the window",
            Math.Abs(late[0].Seconds - 300) < 0.01, $"{late[0].Seconds}s");
        Check("and the last runs to the end of it",
            Math.Abs(late[1].Seconds - 600) < 0.01, $"{late[1].Seconds}s");

        // The recorder closes a segment on a keyframe and opens the next on the following frame,
        // so a fraction of a second between them is the seam and not a fault. Refusing on those
        // would mean every multi-segment export needed acknowledging, which would make the
        // acknowledgement meaningless.
        var seam = new List<ExportPiece> { Piece("10:00:00", 299.6), Piece("10:05:00", 300) };

        Check("the seam between two segments is not reported as a gap",
            Export.GapsIn(seam, from, DateTimeOffset.Parse("2026-08-20T10:10:00-07:00")).Count == 0);

        // Overlapping pieces must not produce a negative or phantom gap.
        var overlap = new List<ExportPiece> { Piece("10:00:00", 700), Piece("10:05:00", 900) };

        Check("overlapping footage is not a gap",
            Export.GapsIn(overlap, from, to).Count == 0);
    }

    /// <summary>
    /// A spliced file is shorter than the span it was drawn from, and describing it as a range
    /// would be the same false impression the gap list exists to correct.
    /// </summary>
    /// <summary>
    /// The caption a stamped export burns onto the picture, and the filtergraph quoting under it.
    ///
    /// <para><b>Both halves of this were wrong first time and neither failed loudly.</b> The
    /// quoting was refused outright by FFmpeg - which at least stopped the export - and the clock
    /// ran <b>twenty seconds fast</b> while looking perfectly plausible, which is the failure this
    /// whole feature exists to avoid: a time on evidence that is confidently wrong.</para>
    ///
    /// <para>The escaping is pinned against the forms measured to work rather than described, and
    /// the anchor is pinned because the obvious choice - where the cut starts - is the wrong one.
    /// drawtext sees the concatenated input's own timeline, so the clock is anchored to where the
    /// source begins and the seek takes care of itself.</para>
    /// </summary>
    private static void AStampedExportSaysTheRightTime()
    {
        // Measured against this FFmpeg: quoted AND with the colon escaped. Quoting alone,
        // escaping alone, and a doubled backslash were all refused.
        Check("a filtergraph value is quoted and its colons escaped",
            Export.Quote("C:/Windows/Fonts/consola.ttf") == @"'C\:/Windows/Fonts/consola.ttf'",
            Export.Quote("C:/Windows/Fonts/consola.ttf"));

        // A camera called this would not draw a wrong caption - it would refuse the export, at
        // the moment somebody needs the footage.
        Check("a camera name with a colon in it is escaped rather than splitting the filter",
            Export.Quote("Bay 2: rear") == @"'Bay 2\: rear'");

        Check("and one with an apostrophe closes, escapes and reopens the quoting",
            Export.Quote("Ann's door") == @"'Ann'\''s door'");

        Check("a backslash is doubled before anything else is escaped",
            Export.Quote(@"back\side") == @"'back\\side'");

        Check("an expression this code built itself is quoted and not re-escaped",
            Export.Quote(@"%{pts\:localtime\:1}", already: true) == @"'%{pts\:localtime\:1}'");

        var plan = new ExportPlan
        {
            Camera = "cam-27",
            CameraName = "OFFICE 2",
            Tier = ExportTier.Clips,
            Pieces = [new ExportPiece("x.mp4", DateTimeOffset.Parse("2026-09-04T10:08:12.9-07:00"), 70, 1)]
        };

        var caption = Export.CaptionFilter(plan, 2160, "C:/Windows/Fonts/consola.ttf");

        Check("the caption names the camera and its name",
            caption.Contains("'cam-27 - OFFICE 2'"), caption);

        // 10:08:12.900 rounds to :13. Truncating would anchor at :12 and draw every caption a
        // second LATE, which is the one direction this project never errs in.
        var epoch = DateTimeOffset.Parse("2026-09-04T10:08:13-07:00").ToUnixTimeSeconds();

        Check("the clock is anchored to where the SOURCE begins, not where the cut does",
            caption.Contains($@"localtime\:{epoch}"), caption);

        Check("and it is rounded to the nearest second, so it can only read early",
            !caption.Contains($@"localtime\:{epoch - 1}"));

        // setpts was tried and does not move what drawtext reads, so its presence would mean
        // somebody had gone back to anchoring on the cut.
        Check("nothing tries to renumber the timeline, which was measured not to help",
            !caption.Contains("setpts"));

        Check("the camera's name is drawn literally, so a name containing %{ is not expanded",
            caption.Contains("expansion=none"));

        var small = Export.CaptionFilter(plan, 240, "f.ttf");

        Check("the caption is sized to the picture, with a floor for the substream tier",
            small.Contains("fontsize=14") && caption.Contains("fontsize=83"),
            $"{small.Contains("fontsize=14")} / {caption.Contains("fontsize=83")}");
    }

    /// <summary>
    /// Exporting from a clip that has not closed yet, which used to be refused outright.
    ///
    /// <para><b>The refusal was about the start, not the length.</b> Without a sidecar a clip's
    /// start is reconstructed from its filename, and the filename is stamped when the clip opens -
    /// which is the moment of the <i>trigger</i>, while the footage began a whole pre-roll
    /// earlier. Measured on this fleet that is ten seconds and more. Cut a wall-clock window
    /// against that start and the file handed over is of the wrong moment under the right label,
    /// which is the one failure an evidence export must never have. So the recorder now writes the
    /// sidecar when it opens the clip, carrying the true footage start, and only the length waits
    /// for the close.</para>
    ///
    /// <para>The flushed length is measured rather than assumed, and the measurement is injected
    /// here: what is worth pinning is what the planner does with the answer, and a check needing
    /// FFmpeg present would fail on machines where nothing is wrong.</para>
    /// </summary>
    private static void AClipStillBeingRecordedCanBeExportedFromWhereItReallyBegan()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            var config = new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = root },
                Cameras = { new CameraConfig { Id = "cam-17", Host = "192.168.20.17" } }
            };

            var today = DateTime.Today;
            var dir = Path.Combine(root, "cam-17", today.ToString("yyyy-MM-dd"));
            Directory.CreateDirectory(dir);

            // The trigger fired at 09:08:30 and the clip carries ten seconds of pre-roll, so the
            // footage begins at 09:08:20 - and the filename says the later of the two. That
            // difference is the whole of what this check exists for.
            var trigger = new DateTimeOffset(today.AddHours(9).AddMinutes(8).AddSeconds(30));
            var began = trigger.AddSeconds(-10);

            var path = Path.Combine(dir, $"192_168_20_17-{trigger.LocalDateTime:yyyyMMdd-HHmmss}.mp4");
            File.WriteAllBytes(path, new byte[4096]);

            // What the recorder writes the moment it opens a clip: everything already known, and
            // no length.
            ClipIndex.WriteSidecar(
                new ClipResult(path, began, Frames: 45, Fragments: 1, Bytes: 4096, Trigger: "pixel")
                {
                    TriggerAt = trigger - began,
                    Width = 4096,
                    Height = 1944,
                    Codec = "hvc1"
                },
                open: true);

            var entry = ClipIndex.Find(config, $"cam-17/{today:yyyy-MM-dd}/{Path.GetFileName(path)}");

            Check("a clip that has just opened has an index entry",
                entry is not null);

            Check("it carries the moment the footage began, not the moment of the trigger",
                entry!.Started == began, $"{entry.Started:HH:mm:ss} against {began:HH:mm:ss}");

            Check("it carries no length, because that is the one thing not yet knowable",
                entry.Seconds == 0);

            Check("and it reads as a clip in progress",
                entry.Recording);

            // 90 seconds have been flushed. The stand-in is what ffprobe reports on the real
            // thing - measured at 185.917s against a last packet of 185.810s on a live cam-17
            // clip, so the container does answer this while it is still being written.
            Task<double> Flushed(string _, CancellationToken __) => Task.FromResult(90.0);

            // Sixteen seconds out of the middle, which is what the review page's in and out marks
            // produce and what was refused before.
            var from = began.AddSeconds(20);
            var to = began.AddSeconds(36);

            var plan = Export.PlanAsync(config, "cam-17", from, to, ExportTier.Clips,
                                        measure: Flushed).GetAwaiter().GetResult();

            Check("a window inside what has been flushed is exportable while the clip is open",
                plan.Problems.Count == 0 && plan.Pieces.Count == 1,
                plan.Problems.Count > 0 ? plan.Problems[0] : $"{plan.Pieces.Count} piece(s)");

            // Guarded rather than indexed straight into: a check that throws takes the rest of
            // the suite down with it, so a regression here would hide every check after it.
            Check("and the piece is cut from where the footage really began",
                plan.Pieces is [{ } only] && only.Started == began);

            Check("with the measured length rather than the sidecar's zero",
                plan.Pieces is [{ } cut] && Math.Abs(cut.Seconds - 90) < 0.001);

            Check("nothing is missing from a window the flushed footage covers",
                plan.Gaps.Count == 0);

            Check("and the file says it was still being recorded when the cut was taken",
                plan.SourceStillRecording);

            Check("which reaches the manifest, because the original will have grown since",
                Export.Manifest(plan, ExportMode.Copy, "tester", "claim 2026-114", from, 16)
                      .Contains("STILL BEING RECORDED"));

            // The half nobody may be allowed to discover afterwards: asking for more than has been
            // written must come back as a declared gap, never as a quietly short file.
            var past = Export.PlanAsync(config, "cam-17", began.AddSeconds(80), began.AddSeconds(140),
                                        ExportTier.Clips, measure: Flushed).GetAwaiter().GetResult();

            Check("asking past the last flushed frame is a declared gap, not a short file",
                past.Gaps is [{ } tail] && Math.Abs(tail.Seconds - 50) < 0.001,
                $"{past.Gaps.Count} gap(s)");

            // A recorder that died leaves the entry flagged open for ever. It is not being
            // recorded - and it is still exportable, because its sidecar recorded where its
            // footage began before anything went wrong.
            File.SetLastWriteTime(path, DateTime.Now.AddMinutes(-10));
            var stale = ClipIndex.Find(config, $"cam-17/{today:yyyy-MM-dd}/{Path.GetFileName(path)}");

            Check("a clip left open by a recorder that died is not reported as recording",
                stale is { Recording: false });

            var abandoned = Export.PlanAsync(config, "cam-17", from, to, ExportTier.Clips,
                                             measure: Flushed).GetAwaiter().GetResult();

            Check("but it can still be exported, because its start was written down",
                abandoned.Problems.Count == 0 && abandoned.Pieces.Count == 1);

            Check("and that one is not described as still recording",
                !abandoned.SourceStillRecording);

            // The case that is still refused, and must be: no sidecar at all, so the start is the
            // filename's and is late by the pre-roll.
            File.Delete(ClipIndex.SidecarFor(path));
            File.SetLastWriteTime(path, DateTime.Now);

            var nameOnly = Export.PlanAsync(config, "cam-17", from, to, ExportTier.Clips,
                                            measure: Flushed).GetAwaiter().GetResult();

            Check("a clip recording with no index entry at all is still refused",
                nameOnly.Problems.Exists(x => x.Contains("not known to the second")),
                nameOnly.Problems.Count > 0 ? nameOnly.Problems[0] : "no problem reported");

            Check("and nothing is planned from a start that is late by the pre-roll",
                nameOnly.Pieces.Count == 0);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static void ASplicedExportIsNotDescribedAsARange()
    {
        var from = DateTimeOffset.Parse("2026-08-20T10:00:00-07:00");
        var to = DateTimeOffset.Parse("2026-08-20T10:40:00-07:00");

        var plan = new ExportPlan
        {
            Camera = "cam-23", CameraName = "Deck", Tier = ExportTier.Clips,
            From = from, To = to,
            Pieces = [Piece("10:00:00", 60), Piece("10:30:00", 60)]
        };

        plan = plan with { Gaps = Export.GapsIn(plan.Pieces, from, to) };

        Check("two clips half an hour apart leave gaps", plan.Gaps.Count == 2, $"{plan.Gaps.Count}");
        Check("only the footage counts as covered",
            Math.Abs(plan.CoveredSeconds - 120) < 0.01, $"{plan.CoveredSeconds}s");

        var spliced = Export.Manifest(plan, ExportMode.Copy, "opal", "claim 114", from, 120);

        Check("the manifest refuses to call a spliced file a range",
            !spliced.Contains("This file covers") && spliced.Contains("does NOT run continuously"));

        Check("and it says what the last footage in it is",
            Export.LastMoment(plan) == DateTimeOffset.Parse("2026-08-20T10:31:00-07:00"),
            Export.LastMoment(plan).ToString("HH:mm:ss"));

        var whole = plan with { Pieces = [Piece("10:00:00", 2400)], Gaps = [] };
        var clean = Export.Manifest(whole, ExportMode.Copy, "opal", null, from, 2400);

        Check("a gapless one is described as a range, and says so",
            clean.Contains("This file covers") && clean.Contains("continuously"));

        Check("a re-encode says on its face that the pictures are not the camera's own",
            Export.Manifest(whole, ExportMode.H264, "opal", null, from, 2400)
                  .Contains("RE-ENCODED"));

        Check("and a copy says the opposite",
            clean.Contains("Copied, not re-encoded"));
    }

    /// <summary>
    /// The window a person types. The overnight case is the one that matters: an incident at
    /// 23:50 runs into the next morning, and a bare end time that landed on the same day would
    /// silently produce a window that ends before it starts.
    /// </summary>
    private static void AWindowCanBeTypedTheWayPeopleSayIt()
    {
        var start = ExportCommand.When("2026-08-20 14:20:00");

        Check("an absolute time parses", start is not null);
        Check("and it is local", start?.LocalDateTime.Hour == 14, $"{start?.LocalDateTime:HH:mm}");

        Check("+20m is twenty minutes later",
            ExportCommand.When("+20m", start) == start!.Value.AddMinutes(20));
        Check("+90s is ninety seconds later",
            ExportCommand.When("+90s", start) == start!.Value.AddSeconds(90));
        Check("+2h is two hours later",
            ExportCommand.When("+2h", start) == start!.Value.AddHours(2));

        var evening = ExportCommand.When("2026-08-20 23:50:00");

        Check("a bare time after the start is the same evening",
            ExportCommand.When("23:55", evening)?.LocalDateTime.Day == 20);

        // The overnight case. 00:10 is not ten minutes before midnight on the 20th; it is the
        // following morning, and that is exactly the window an overnight incident falls in.
        Check("a bare time before the start is the next morning, not a negative window",
            ExportCommand.When("00:10", evening)?.LocalDateTime.Day == 21,
            ExportCommand.When("00:10", evening)?.LocalDateTime.ToString("dd HH:mm"));

        Check("nonsense is refused rather than guessed at",
            ExportCommand.When("sometime tuesday") is null);
    }

    /// <summary>
    /// The two judgements <c>autostart</c> makes before it will arm anything.
    ///
    /// <para>Both are checks about a fleet and a path rather than about Task Scheduler, which is
    /// why <see cref="Autostart.Blockers"/> takes them as arguments - the alternative is a check
    /// that can only run on a Windows host with an entry already installed, which is to say a
    /// check that never runs.</para>
    ///
    /// <para>The direction matters more than the wording. Both of these fail towards
    /// <b>not installing</b>: a refusal costs somebody a second command, and the thing being
    /// refused is a recorder that comes up every morning and records nothing while every visible
    /// signal - the light, the page, the task's own history - looks exactly as it did before.</para>
    /// </summary>
    /// <summary>
    /// The dependency OpenTrueView cannot work without, and the several ways of being wrong about it.
    ///
    /// <para>Every check here exists because of one outage. On 2026-08-22 six cameras recorded
    /// nothing for six hours: FFmpeg was on one account's user <c>PATH</c> and the recorder had
    /// moved to a start-up task running as SYSTEM, so every pixel detector threw on start-up and
    /// nothing anywhere said so. The heartbeat reported all fourteen cameras as watching.</para>
    ///
    /// <para>The sharpest check is the second group: <b>the naive version of this check would have
    /// passed</b>, on that host, on that morning, every time it was run - because whoever runs a
    /// check runs it at a console as the account whose <c>PATH</c> has FFmpeg on it. A test that
    /// only asserted "the probe finds ffmpeg" would be re-creating the blind spot.</para>
    /// </summary>
    private static void FfmpegIsCheckedRatherThanAssumed()
    {
        // Measured, not assumed - and this run is proof the mechanism works at all, because the
        // recorder starts it exactly this way.
        var probe = Ffmpeg.Probe();

        Check("ffmpeg is resolvable from the self-test, and says which build",
            probe.Resolvable && probe.Version is { Length: > 0 });

        Check("a probe that resolved reports no failure, and one that failed reports why",
            probe.Resolvable ? probe.Failure is null : probe.Failure is { Length: > 0 });

        // The version line is parsed rather than printed whole, and the shape it is parsed out of
        // is a real one from this host.
        Check("the build is taken out of ffmpeg's own version line",
            Ffmpeg.Shorten("ffmpeg version 9.0-full_build-www.gyan.dev Copyright (c) 2000-2026")
                == "9.0-full_build-www.gyan.dev");

        Check("a version line in an unexpected shape is passed through rather than mangled",
            Ffmpeg.Shorten("something else entirely") == "something else entirely"
            && Ffmpeg.Shorten(null) is null && Ffmpeg.Shorten("") is null);

        // PATH parsing has to survive what real PATHs contain: quoted entries, trailing
        // separators and blank segments. Getting this wrong makes the search silently short.
        var split = Ffmpeg.Split($"a{Path.PathSeparator}\"b\"{Path.PathSeparator}{Path.PathSeparator} c ").ToList();

        Check("quoted, blank and padded PATH entries are all read as directories",
            split.Count == 3 && split[0] == "a" && split[1] == "b" && split[2] == "c");

        // ---- the distinction the whole class exists for --------------------------------------
        //
        // "Can I start it" and "can the account that records the property start it" are different
        // questions. OnlyForMe is the state that reads as healthy and is not - and it is only ever
        // true when the first answer is yes and the second is a definite no.
        Check("resolvable here and not for a service is the state that reads as working",
            new FfmpegProbe { Resolvable = true, ForAService = false }.OnlyForMe);

        Check("resolvable for both is not that state",
            !new FfmpegProbe { Resolvable = true, ForAService = true }.OnlyForMe);

        Check("not resolvable at all is a plain failure rather than the misleading one",
            !new FfmpegProbe { Resolvable = false, ForAService = false }.OnlyForMe);

        // Unknown is not false. Off Windows there is no user/machine split to answer, and an
        // unreadable machine PATH settles nothing - neither may be reported as a fault.
        Check("a service question that cannot be answered is not reported as a failure",
            !new FfmpegProbe { Resolvable = true, ForAService = null }.OnlyForMe);

        // ---- the consequence, which is the half nobody can work out by looking ----------------
        //
        // A camera with a working event service loses its second opinion and keeps cutting clips.
        // One with pixel detection as its only trigger stops entirely. Only the second kind is an
        // outage, and folding them together would either understate a blackout or cry wolf.
        var fleet = new OpenTrueViewConfig();

        fleet.Cameras.Add(new CameraConfig
        {
            Id = "cam-pixel", Host = "10.0.0.1", Enabled = true,
            Tuning = new RecordingOverrides { MotionMode = "pixel" }
        });

        fleet.Cameras.Add(new CameraConfig
        {
            Id = "cam-onvif", Host = "10.0.0.2", Enabled = true, EventsUrl = "http://10.0.0.2/e",
            Tuning = new RecordingOverrides { MotionMode = "onvif" }
        });

        fleet.Cameras.Add(new CameraConfig
        {
            Id = "cam-off", Host = "10.0.0.3", Enabled = true,
            Tuning = new RecordingOverrides { MotionMode = "off" }
        });

        fleet.Cameras.Add(new CameraConfig
        {
            Id = "cam-disabled", Host = "10.0.0.4", Enabled = false,
            Tuning = new RecordingOverrides { MotionMode = "pixel" }
        });

        var dark = Ffmpeg.CamerasThatWouldRecordNothing(fleet);

        Check("only the cameras with no trigger but pixel detection would record nothing",
            dark.Count == 1 && dark[0] == "cam-pixel");

        Check("a disabled camera is not counted among them",
            !dark.Contains("cam-disabled"));

        Check("the consequence is named camera by camera rather than counted",
            Ffmpeg.Consequences(fleet).Any(l => l.Contains("cam-pixel")));

        Check("a fleet that needs no pixel detection has no consequence to report",
            Ffmpeg.Consequences(new OpenTrueViewConfig()).Count == 0);
    }

    private static void AutostartRefusesAnInstallThatWouldRecordNothing()
    {
        const string live = @"C:\ProgramData\OpenTrueView\opentrueview.json";

        var fleet = new[] { "cam-17", "cam-20" };

        Check("a start-up entry is refused when a password is bound to one account",
            Autostart.Blockers(fleet, atLogon: false, live, live).Count == 1);

        Check("and the refusal names the cameras rather than counting them",
            Autostart.Blockers(fleet, atLogon: false, live, live)[0].Contains("cam-17, cam-20"));

        // The same fleet at log on is fine, because the account that saved the secrets is the
        // account that would be reading them. This is the whole reason there are two ways in.
        Check("the same fleet installs at log on, where the account is the one that saved them",
            Autostart.Blockers(fleet, atLogon: true, live, live).Count == 0);

        Check("a fleet with nothing account-bound installs either way",
            Autostart.Blockers([], atLogon: false, live, live).Count == 0);

        // An entry cannot carry OPENTRUEVIEW_CONFIG, so installing from a scratch environment would
        // arm the live fleet under the impression of arming the scratch one.
        var scratch = @"C:\scratch\opentrueview.json";

        Check("installing while pointed at another config is refused",
            Autostart.Blockers([], atLogon: true, scratch, live).Count == 1);

        Check("and it says which config each one is",
            Autostart.Blockers([], atLogon: true, scratch, live)[0].Contains(scratch)
            && Autostart.Blockers([], atLogon: true, scratch, live)[0].Contains(live));

        // Both at once is two refusals and not one: somebody who clears OPENTRUEVIEW_CONFIG and
        // re-runs should meet the password one rather than a fresh surprise.
        Check("two problems are reported as two, not the first one found",
            Autostart.Blockers(fleet, atLogon: false, scratch, live).Count == 2);

        // ---- FFmpeg, the third thing the move to SYSTEM cost ---------------------------------
        //
        // Shaped exactly like the password refusal above, because it is the same failure: the task
        // is created, it runs every boot, the recorder arms every camera, and the ones that need
        // pixel detection quietly never cut a clip.
        string[] pixelOnly = ["cam-25", "cam-45"];

        Check("a start-up entry is refused when a service could not start FFmpeg",
            Autostart.Blockers([], atLogon: false, live, live,
                ffmpegForAService: false, pixelOnlyCameras: pixelOnly).Count == 1);

        Check("and that refusal names the cameras that would go dark",
            Autostart.Blockers([], atLogon: false, live, live,
                ffmpegForAService: false, pixelOnlyCameras: pixelOnly)[0].Contains("cam-25, cam-45"));

        // At log on it runs as the account this was measured against, so there is nothing to say.
        Check("the same host installs at log on, where the account's own PATH is what runs",
            Autostart.Blockers([], atLogon: true, live, live,
                ffmpegForAService: false, pixelOnlyCameras: pixelOnly).Count == 0);

        // A fleet with no pixel-only camera loses thumbnails and keeps its footage. Refusing to
        // install over that is the crying-wolf direction, and this project has decided that
        // question the same way about a down ONVIF service.
        Check("a fleet with nothing depending on pixel detection is not refused over FFmpeg",
            Autostart.Blockers([], atLogon: false, live, live,
                ffmpegForAService: false, pixelOnlyCameras: []).Count == 0);

        // Unsure is not a reason to refuse - the same rule the stop-warning follows about an
        // unreadable heartbeat, and the one HostFirewall follows about an open port.
        Check("a machine PATH that could not be read settles nothing and does not refuse",
            Autostart.Blockers([], atLogon: false, live, live,
                ffmpegForAService: null, pixelOnlyCameras: pixelOnly).Count == 0);

        Check("FFmpeg being where a service can find it is not a refusal",
            Autostart.Blockers([], atLogon: false, live, live,
                ffmpegForAService: true, pixelOnlyCameras: pixelOnly).Count == 0);

        // It is a fault about the recorder's footage. The web app loses thumbnails, which is worth
        // saying in the text and is not worth refusing a web entry over.
        Check("the FFmpeg refusal is the recorder's, not the web app's",
            Autostart.Blockers([], atLogon: false, live, live, atAConsole: true,
                role: Autostart.Role.Web, unreadableBySystem: [],
                ffmpegForAService: false, pixelOnlyCameras: pixelOnly).Count == 0);

        // Both at once is two refusals, for the same reason the password and config ones are:
        // somebody who fixes one should meet the other rather than a fresh surprise.
        Check("a fleet with both problems is refused twice over",
            Autostart.Blockers(fleet, atLogon: false, live, live,
                ffmpegForAService: false, pixelOnlyCameras: pixelOnly).Count == 2);

        // The same path spelled differently is the same path. On Windows that includes case,
        // which is how a config named on the command line and one resolved from ProgramData
        // would otherwise read as a disagreement.
        // A Windows path, so a Windows check: on Linux there is no ProgramData to spell twice.
        if (OperatingSystem.IsWindows())
            Check("the same config spelled differently is not a disagreement",
                Autostart.Blockers([], atLogon: true,
                    @"C:\ProgramData\OpenTrueView\..\OpenTrueView\opentrueview.json", live).Count == 0);

        // An entry's config comes from the entry's own executable, not from wherever the process
        // reading it happens to live. Those agree on a normal install, which is what makes the
        // disagreement worth pinning: it showed up only when a scratch site read back an entry
        // pointing somewhere else, and it claimed the entry used the scratch config.
        Check("an entry's config is resolved from its own executable, not the reader's",
            Autostart.ConfigFor(@"C:\OpenTrueView\OpenTrueView.Probe.exe") == OpenTrueViewConfig.InstalledPath,
            Autostart.ConfigFor(@"C:\OpenTrueView\OpenTrueView.Probe.exe"));

        Check("and an entry with no executable falls back to the installed path",
            Autostart.ConfigFor(null) == OpenTrueViewConfig.InstalledPath);

        // The web app's version of the account question. It reads no camera passwords, so the
        // check above says nothing about it - what it reads is the account store and the
        // certificate's private key, and until 2026-08-22 those were hardened to owner plus
        // Administrators, which SYSTEM is not a member of.
        Check("a start-up entry for the web app is refused when SYSTEM cannot read its secrets",
            Autostart.Blockers([], atLogon: false, live, live,
                atAConsole: true, Autostart.Role.Web, ["users.json"]).Count == 1);

        Check("and it names the files rather than counting them",
            Autostart.Blockers([], atLogon: false, live, live,
                atAConsole: true, Autostart.Role.Web, ["users.json"])[0].Contains("users.json"));

        Check("at log on it is not a problem, because it runs as the account that owns them",
            Autostart.Blockers([], atLogon: false, live, live,
                atAConsole: true, Autostart.Role.Web, []).Count == 0
            && Autostart.Blockers([], atLogon: true, live, live,
                atAConsole: true, Autostart.Role.Web, ["users.json"]).Count == 0);

        // The two checks are per role and must not leak into each other: a fleet with
        // account-bound camera passwords says nothing about whether the web app can start, and
        // unreadable secrets say nothing about the recorder.
        Check("the camera-password check does not fire for the web app",
            Autostart.Blockers(fleet, atLogon: false, live, live,
                atAConsole: true, Autostart.Role.Web, []).Count == 0);

        Check("and the secrets check does not fire for the recorder",
            Autostart.Blockers([], atLogon: false, live, live,
                atAConsole: true, Autostart.Role.Recorder, ["users.json"]).Count == 0);

        Check("the two entries are different tasks, so one does not overwrite the other",
            Autostart.Role.Recorder.TaskName != Autostart.Role.Web.TaskName
            && Autostart.Role.Recorder.Exe != Autostart.Role.Web.Exe);

        // Denied is not absent. Reading the one as the other reported a boot entry that was armed
        // and running as "nothing brings the recorder back", which is the worst direction for
        // this particular answer to be wrong in.
        Check("a task this account may not read is not reported as a task that is not there",
            Autostart.Denied("ERROR: Access is denied.", 1));

        Check("and a task that is genuinely absent is not read as a denial",
            !Autostart.Denied("ERROR: The system cannot find the file specified.", 1));

        Check("a successful run is never a denial, whatever it printed",
            !Autostart.Denied("Access is denied", 0));

        Check("a build output directory is recognised as one",
            Autostart.LooksLikeBuildOutput(@"C:\src\OpenTrueView\OpenTrueView.Probe\bin\Debug\net10.0\OpenTrueView.Probe.exe")
            && Autostart.LooksLikeBuildOutput("/home/x/OpenTrueView.Probe/bin/Release/net10.0/OpenTrueView.Probe"));

        Check("and an install is not",
            !Autostart.LooksLikeBuildOutput(@"C:\Program Files\OpenTrueView\OpenTrueView.Probe.exe")
            && !Autostart.LooksLikeBuildOutput("/opt/opentrueview/OpenTrueView.Probe"));
    }

    /// <summary>
    /// The hole that arming a start-up entry on an empty site leaves behind, from both ends.
    ///
    /// <para><see cref="Autostart.Blockers"/> asks whether SYSTEM could open this fleet's camera
    /// passwords, of the fleet that exists when somebody installs. A first install is the one
    /// state where that question has no answer, so the entry is armed correctly over nothing - and
    /// every camera added afterwards defaults to the exact password scope it would have refused.
    /// Two fixes, pinned apart because they fail differently: the install refuses over an empty
    /// fleet, and writing a password asks the question again.</para>
    /// </summary>
    private static void AStartUpEntryArmedOverNothingIsAnEntryOverNothing()
    {
        const string live = @"C:\ProgramData\OpenTrueView\opentrueview.json";

        // ------------------------------------------------------ the install half

        Check("a start-up entry is refused on a site with no cameras yet",
            Autostart.Blockers([], atLogon: false, live, live, fleetIsEmpty: true).Count == 1);

        Check("and it says to add the cameras first rather than naming a password to move",
            Autostart.Blockers([], atLogon: false, live, live, fleetIsEmpty: true)[0]
                .Contains("Add the cameras first"));

        // At log on the account that will read those secrets is the account that will write them,
        // so there is nothing an empty fleet could later become that is wrong.
        Check("an empty site installs at log on, where there is nothing to be wrong about",
            Autostart.Blockers([], atLogon: true, live, live, fleetIsEmpty: true).Count == 0);

        Check("and the web entry is not refused over a fleet it does not read",
            Autostart.Blockers([], atLogon: false, live, live,
                atAConsole: true, Autostart.Role.Web, fleetIsEmpty: true).Count == 0);

        Check("a site that has cameras is not refused for having none",
            Autostart.Blockers([], atLogon: false, live, live, fleetIsEmpty: false).Count == 0);

        // ---------------------------------------------- what the entry is, as far as we can see

        Check("an entry armed at start-up is read as one",
            Autostart.BootEntryOf(new AutostartReport { Armed = true, AtBoot = true })
            == Autostart.BootEntry.Yes);

        Check("an entry that waits for a logon is not",
            Autostart.BootEntryOf(new AutostartReport { Armed = true, AtBoot = false })
            == Autostart.BootEntry.No);

        Check("a start-up entry that is switched off is not armed, so it is not one either",
            Autostart.BootEntryOf(new AutostartReport { Armed = false, AtBoot = true })
            == Autostart.BootEntry.No);

        // The same rule the report itself follows: refused is not absent. Reading it as No here
        // would make the warning below silent on exactly the host it was written for.
        Check("an entry this account may not read settles nothing, rather than settling No",
            Autostart.BootEntryOf(new AutostartReport { Installed = true, Unreadable = true })
            == Autostart.BootEntry.CannotTell);

        // ------------------------------------------------------------------ the warning half

        string[] none = [];
        string[] machineScoped = ["dpapi-machine", "dpapi-machine", "plain"];
        string[] userScopedFleet = ["dpapi-user", "dpapi-user"];

        Check("a user-scoped password on a site whose recorder starts at boot is warned about",
            Autostart.PasswordScopeWarning(["cam-28"], machineScoped, Autostart.BootEntry.Yes)
                is not null);

        Check("and it names the camera rather than counting it",
            Autostart.PasswordScopeWarning(["cam-28"], machineScoped, Autostart.BootEntry.Yes)!
                .Contains("cam-28"));

        Check("and the remedy is the one that does not make anybody retype a password",
            Autostart.PasswordScopeWarning(["cam-28"], machineScoped, Autostart.BootEntry.Yes)!
                .Contains("config passwd cam-28 --rescope machine --apply"));

        // A subnet add is the one time this fires with a list in it, and fourteen commands is not
        // the remedy for fourteen cameras.
        Check("several cameras get one command rather than one command each",
            Autostart.PasswordScopeWarning(["cam-1", "cam-2"], machineScoped, Autostart.BootEntry.Yes)!
                .Contains("config passwd all --rescope machine --apply"));

        Check("and a whole fleet is described as the grey light it would produce",
            Autostart.PasswordScopeWarning(["cam-1", "cam-2"], none, Autostart.BootEntry.Yes)!
                .Contains("stays grey"));

        Check("nothing user-scoped, nothing to say",
            Autostart.PasswordScopeWarning([], machineScoped, Autostart.BootEntry.Yes) is null);

        // No entry is a certainty rather than an unknown, so this is the safe silence and not the
        // dangerous one.
        Check("a site with no start-up entry is not warned about a scope that suits it",
            Autostart.PasswordScopeWarning(["cam-28"], machineScoped, Autostart.BootEntry.No) is null);

        // The inference, which is what makes this useful from an ordinary console: a task created
        // elevated cannot be queried by one, which is the normal state of this very host.
        Check("an unreadable entry plus a fleet held at machine scope is enough to warn",
            Autostart.PasswordScopeWarning(["cam-28"], machineScoped, Autostart.BootEntry.CannotTell)
                is not null);

        Check("and it says it could not read the entry rather than asserting there is one",
            Autostart.PasswordScopeWarning(["cam-28"], machineScoped, Autostart.BootEntry.CannotTell)!
                .Contains("cannot read the entry"));

        // The crying-wolf direction. A site that never chose machine scope has shown no sign of a
        // boot entry, and warning on every add for ever is how a warning stops being read.
        Check("an unreadable entry on a site that never chose machine scope stays quiet",
            Autostart.PasswordScopeWarning(["cam-28"], userScopedFleet, Autostart.BootEntry.CannotTell)
                is null);

        Check("and so does one on a site with no other cameras at all",
            Autostart.PasswordScopeWarning(["cam-28"], none, Autostart.BootEntry.CannotTell) is null);

        // Both surfaces, one judgement - only the remedy differs. The same split as Blockers.
        Check("a browser is told which tick-box, not which command",
            Autostart.PasswordScopeWarning(["cam-28"], machineScoped, Autostart.BootEntry.Yes, atAConsole: false)
                is { } web && web.Contains("service account") && !web.Contains("config passwd"));

        StillReachedFromTheCommandThatWritesAPassword();
    }

    /// <summary>
    /// The other half, and the half that would pass every check above while being useless: a
    /// judgement nothing calls.
    ///
    /// <para>Driven through the real command against a scratch site, with the boot entry's answer
    /// supplied rather than read - see <c>Autostart.PretendBootEntry</c>, which exists because a
    /// check that reads this host's own Task Scheduler passes or fails for reasons that have
    /// nothing to do with the code. Off Windows there is no such thing as a user-scoped secret at
    /// all, so the same check asserts the stronger fact instead: the warning is unreachable there
    /// by construction.</para>
    /// </summary>
    private static void StillReachedFromTheCommandThatWritesAPassword()
    {
        if (!OperatingSystem.IsWindows())
        {
            // Off Windows a password is sealed under the machine's key, which every account that
            // can read the key can open - so there is no user scope for this warning to be about.
            var scratchKey = Path.Combine(Path.GetTempPath(), $"otv-scope-key-{Guid.NewGuid():N}");
            SealedBox.KeyPathForTests = Path.Combine(scratchKey, "secret.key");
            try
            {
                Check("and the command that writes one still reaches it - off Windows, by there being no such scope",
                    Secret.Protect("x", machineScope: false, _ => { }) is { Enc: "sealed" });
            }
            finally
            {
                SealedBox.KeyPathForTests = null;
                try { Directory.Delete(scratchKey, recursive: true); } catch { }
            }
            return;
        }

        var scratch = Path.Combine(Path.GetTempPath(), "otv-scope-" + Guid.NewGuid().ToString("N"));
        var previous = Environment.GetEnvironmentVariable("OPENTRUEVIEW_CONFIG");
        var stdout = Console.Out;
        var captured = new StringWriter();

        try
        {
            Directory.CreateDirectory(scratch);
            Environment.SetEnvironmentVariable("OPENTRUEVIEW_CONFIG", Path.Combine(scratch, "opentrueview.json"));
            Autostart.PretendBootEntry = Autostart.BootEntry.Yes;

            new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = Path.Combine(scratch, "footage") },
                Cameras =
                [
                    new CameraConfig { Id = "cam-28", Name = "SCRATCH", Host = "192.0.2.28" }
                ]
            }.Save();

            Console.SetOut(captured);
            var exit = ConfigCommands.RunAsync(["config", "passwd", "cam-28", "hunter2"], CancellationToken.None)
                                     .GetAwaiter().GetResult();
            Console.SetOut(stdout);

            var said = captured.ToString();

            Check("and the command that writes one still reaches it, which is the wiring that could go missing",
                exit == 0 && said.Contains("cam-28 --rescope machine --apply"),
                exit == 0 ? "wrote the password and said nothing about it" : $"exit {exit}");

            // The other direction, through the same entry point: --machine is the scope a boot
            // entry can read, so writing one must say nothing at all.
            captured = new StringWriter();
            Console.SetOut(captured);
            ConfigCommands.RunAsync(["config", "passwd", "cam-28", "hunter2", "--machine"], CancellationToken.None)
                          .GetAwaiter().GetResult();
            Console.SetOut(stdout);

            Check("and writing one a start-up entry can read says nothing at all",
                !captured.ToString().Contains("--rescope machine"));
        }
        finally
        {
            Console.SetOut(stdout);
            Autostart.PretendBootEntry = null;
            Environment.SetEnvironmentVariable("OPENTRUEVIEW_CONFIG", previous);
            try { Directory.Delete(scratch, recursive: true); } catch { /* best effort */ }
        }
    }

    // ---------------------------------------------------------------- the object tier

    private static AiOptions Ai(params string[] classes) => new()
    {
        Command = "detector",
        Classes = classes,
        Confidence = 0.4,
        WindowSeconds = 3,
        StaleSeconds = 10
    };

    private static readonly DateTimeOffset T0 = new(2026, 8, 22, 9, 0, 0, TimeSpan.Zero);

    private static ObjectSighting Saw(DateTimeOffset at, params Detection[] found) => new(at, found);

    /// <summary>
    /// The protocol carries no frame numbers, so the count of answers is the only thing keeping
    /// the request and answer streams in step. An answer with nothing in it is still an answer.
    /// </summary>
    private static void OneLinePerFrameIsWhatKeepsTheTwoSidesInStep()
    {
        var empty = DetectorProtocol.Parse("""{"d":[]}""");
        var full = DetectorProtocol.Parse("""{"d":[{"c":"person","p":0.91,"x":0.3,"y":0.2,"w":0.1,"h":0.3}]}""");

        Check("an empty answer is a frame's answer, not a silence",
            empty.Kind == AnswerKind.Detections && empty.Detections.Count == 0,
            $"{empty.Kind}, {empty.Detections.Count} detections");

        Check("a populated answer parses to one detection",
            full.Kind == AnswerKind.Detections && full.Detections.Count == 1
            && full.Detections[0].Class == "person",
            full.Detections.Count == 1 ? full.Detections[0].ToString() : $"{full.Detections.Count}");
    }

    private static void AHandshakeIsNotAFramesAnswer()
    {
        var hello = DetectorProtocol.Parse(
            """{"ready":true,"model":"yolox-nano","classes":80,"input":[416,416]}""");

        Check("the handshake is read as a handshake",
            hello.Kind == AnswerKind.Ready
            && hello.Ready?.Model == "yolox-nano"
            && hello.Ready?.Classes == 80
            && hello.Ready?.Width == 416 && hello.Ready?.Height == 416,
            hello.Ready?.Describe());

        // If this ever counted as a frame's answer, every box for the rest of the run would be
        // attributed to the frame before the one it came from.
        Check("and carries no detections, so it cannot be counted as a frame",
            hello.Detections.Count == 0);

        var quiet = DetectorProtocol.Parse("""{"ready":true}""");

        Check("a detector that will not say what it is is still ready",
            quiet.Kind == AnswerKind.Ready && quiet.Ready is not null,
            quiet.Ready?.Describe());
    }

    private static void RubbishOnStdoutCostsAFrameAndNotTheTier()
    {
        foreach (var line in new[] { "Loading model...", "", "[1,2,3]", """{"oops":1}""" })
        {
            var answer = DetectorProtocol.Parse(line);

            Check($"'{(line.Length == 0 ? "<blank>" : line)}' is skipped rather than fatal",
                answer.Kind == AnswerKind.Unrecognised && answer.Complaint is not null,
                answer.Complaint);
        }

        // A box with no label is not a detection of anything, and inventing a name for it would
        // put an unfilterable class into a gate that has to decide what to do with it.
        var unlabelled = DetectorProtocol.Parse("""{"d":[{"p":0.9,"x":0,"y":0,"w":1,"h":1}]}""");

        Check("a box with no class is dropped, and the answer still counts as a frame",
            unlabelled.Kind == AnswerKind.Detections && unlabelled.Detections.Count == 0);
    }

    /// <summary>
    /// Fractions rather than pixels, for the reason MotionRegion is fractions: the input size is a
    /// tuning parameter, and a box in 416x416 units means somewhere else the day it changes.
    /// </summary>
    private static void BoxesComeBackAsFractionsOfTheFrame()
    {
        var answer = DetectorProtocol.Parse(
            """{"d":[{"c":"car","p":0.55,"x":0.25,"y":0.5,"w":0.125,"h":0.0625}]}""");

        var box = answer.Detections.Single();

        Check("a box round-trips as fractions",
            Math.Abs(box.X - 0.25) < 1e-9 && Math.Abs(box.Y - 0.5) < 1e-9
            && Math.Abs(box.W - 0.125) < 1e-9 && Math.Abs(box.H - 0.0625) < 1e-9,
            $"{box.X},{box.Y} {box.W}x{box.H}");
    }

    /// <summary>
    /// The safe reading of "nobody filled the list in". A gate that suppressed everything because
    /// a field was blank would fail towards recording less, which is the one direction this tier
    /// must never fail in.
    /// </summary>
    private static void AnEmptyClassListMeansAnythingCounts()
    {
        var any = Ai();

        Check("with no classes named, anything the model reports is a subject",
            any.Wanted("person") && any.Wanted("umbrella") && any.Wanted("aeroplane"));

        var window = new SubjectWindow(any);
        window.Record(Saw(T0, new Detection("umbrella", 0.8, 0, 0, 1, 1)));

        Check("and it opens the gate",
            window.Judge(T0).Verdict == GateVerdict.Subject,
            window.Judge(T0).Reason);
    }

    private static void ClassesMatchTheModelsSpellingNotOurs()
    {
        var wanted = Ai("person", " Car ");

        Check("matched case-insensitively and trimmed",
            wanted.Wanted("PERSON") && wanted.Wanted("car"));

        // The failure this guards is a gate that silently passes nothing: 'person' against a model
        // whose label is 'people' looks configured and detects no one.
        Check("and a label the model does not use is not a subject",
            !wanted.Wanted("people") && !wanted.Wanted("truck"));
    }

    private static void SomethingBelowTheConfidenceFloorIsNotASubject()
    {
        var window = new SubjectWindow(Ai("person"));
        window.Record(Saw(T0, new Detection("person", 0.2, 0, 0, 1, 1)));

        Check("a detection under the confidence floor does not open the gate",
            window.Judge(T0).Verdict == GateVerdict.NothingWanted,
            window.Judge(T0).Reason);

        // But it was still an answer - the detector is plainly alive, which is what separates
        // this from the Unknown verdict.
        Check("though it still counts as the detector having answered",
            window.Answers == 1 && window.Subjects == 0);
    }

    private static void ASubjectInsideTheWindowOpensTheGate()
    {
        var window = new SubjectWindow(Ai("person"));
        window.Record(Saw(T0, new Detection("person", 0.91, 0, 0, 1, 1)));
        window.Record(Saw(T0.AddSeconds(1)));   // nothing this frame, detector still answering

        var verdict = window.Judge(T0.AddSeconds(2.5));

        Check("a subject 2.5s ago still opens a 3s window",
            verdict.Verdict == GateVerdict.Subject, verdict.Reason);
    }

    private static void ASubjectOlderThanTheWindowDoesNot()
    {
        var window = new SubjectWindow(Ai("person"));
        window.Record(Saw(T0, new Detection("person", 0.91, 0, 0, 1, 1)));
        window.Record(Saw(T0.AddSeconds(4)));

        var verdict = window.Judge(T0.AddSeconds(4));

        Check("a subject 4s ago does not open a 3s window",
            verdict.Verdict == GateVerdict.NothingWanted, verdict.Reason);
    }

    /// <summary>
    /// The property the whole tier rests on. A dead helper process must not become a site that
    /// silently stopped recording - the same shape as a boot entry that looked identical to no
    /// install, and as four cameras that streamed perfectly and recorded nothing for weeks.
    /// </summary>
    private static void ADetectorThatHasNotAnsweredYetSuppressesNothing()
    {
        var verdict = new SubjectWindow(Ai("person")).Judge(T0);

        Check("before the detector has said anything, the gate is open",
            verdict.Verdict == GateVerdict.Unknown && verdict.Record, verdict.Reason);
    }

    private static void ADetectorThatStoppedAnsweringSuppressesNothing()
    {
        var window = new SubjectWindow(Ai("person"));
        window.Record(Saw(T0));

        var soon = window.Judge(T0.AddSeconds(5));
        var later = window.Judge(T0.AddSeconds(30));

        Check("a detector answering 5s ago is still trusted, and it saw nothing",
            soon.Verdict == GateVerdict.NothingWanted && !soon.Record, soon.Reason);

        Check("one that went quiet 30s ago is not trusted, so the gate opens",
            later.Verdict == GateVerdict.Unknown && later.Record, later.Reason);
    }

    /// <summary>
    /// The two states a naive implementation collapses into one, with opposite consequences:
    /// "it looked and there was nobody there" suppresses, "it never looked" must not.
    /// </summary>
    private static void SeeingNothingAndSayingNothingAreOppositeVerdicts()
    {
        var looked = new SubjectWindow(Ai("person"));
        looked.Record(Saw(T0));

        var silent = new SubjectWindow(Ai("person"));

        Check("saw nothing -> do not record",
            !looked.Judge(T0).Record && looked.Judge(T0).Verdict == GateVerdict.NothingWanted);

        Check("said nothing -> record anyway",
            silent.Judge(T0).Record && silent.Judge(T0).Verdict == GateVerdict.Unknown);
    }

    /// <summary>
    /// A camera left on 'gate' after the detector was removed reads as filtering and is not.
    /// Neither of the two obvious answers is safe - "still gating" stops it recording, "gating is
    /// working" is a lie - so the honest third answer is that the tier is not on at all.
    /// </summary>
    private static void WithNoDetectorConfiguredEveryCameraIsOff()
    {
        var cam = new CameraConfig { Id = "cam-1", Host = "10.0.0.1", Tuning = new() { AiMode = "gate" } };

        var without = new OpenTrueViewConfig { Cameras = [cam] };
        var with = new OpenTrueViewConfig { Cameras = [cam], Ai = new AiOptions { Command = "detector" } };

        Check("no detector configured means the tier is off however the camera is set",
            without.AiModeFor(cam) == OpenTrueViewConfig.AiMode.Off, without.AiModeFor(cam));

        Check("and it comes back on when one is",
            with.AiModeFor(cam) == OpenTrueViewConfig.AiMode.Gate, with.AiModeFor(cam));

        var typo = new CameraConfig { Id = "cam-2", Host = "10.0.0.2", Tuning = new() { AiMode = "gated" } };
        var mistyped = new OpenTrueViewConfig { Cameras = [typo], Ai = new AiOptions { Command = "detector" } };

        Check("a mode nothing recognises resolves to off",
            mistyped.AiModeFor(typo) == OpenTrueViewConfig.AiMode.Off);

        Check("and says so rather than doing it silently",
            mistyped.AiProblems().Any(p => p.Contains("gated")),
            mistyped.AiProblems().FirstOrDefault());
    }

    /// <summary>
    /// Validate is a refusal - 'run' exits 2 on anything it returns - so none of this tier's own
    /// misconfiguration may reach it. An optional classifier that could stop the property being
    /// recorded would be the failure it exists to prevent, built into the front door.
    /// </summary>
    private static void NothingAboutTheObjectTierCanStopTheRecorderStarting()
    {
        var broken = new OpenTrueViewConfig
        {
            Cameras =
            [
                new CameraConfig
                {
                    Id = "cam-1", Host = "10.0.0.1",
                    Record = new ProfileRef { Uri = "rtsp://10.0.0.1/main" },
                    Tuning = new() { AiMode = "gated" }
                }
            ],
            Ai = new AiOptions { Command = "detector", Width = 2, Height = 2, Confidence = 7, Fps = 900 }
        };

        Check("a thoroughly broken object tier is no reason to refuse to record",
            broken.Validate().Count == 0,
            string.Join("; ", broken.Validate()));

        Check("and every one of its problems is still reported",
            broken.AiProblems().Count >= 4, $"{broken.AiProblems().Count} reported");
    }

    /// <summary>
    /// The one property of this protocol that a parser test cannot reach: send a detector N
    /// frames over a real pipe and get N answers back, in order.
    ///
    /// <para>Nothing on the wire carries a frame number, so that count is the only thing keeping
    /// the two sides in step. There is no Python on this host and deliberately never has to be,
    /// so the honest way to exercise it end to end is to be the other end - <c>config ai --stub</c>
    /// is a detector that detects nothing, and this drives it the way the recorder would.</para>
    /// </summary>
    private static void NFramesInIsNAnswersOutOverARealPipe()
    {
        const int w = 32, h = 32, frames = 5;

        var exe = Environment.ProcessPath;

        if (exe is null || !File.Exists(exe))
        {
            Check("N frames in is N answers out", false, "could not find this executable to re-run");
            return;
        }

        using var stub = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe)
        {
            Arguments = $"config ai --stub --size {w}x{h} --say person",
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        });

        if (stub is null) { Check("N frames in is N answers out", false, "the stub did not start"); return; }

        try
        {
            var hello = DetectorProtocol.Parse(stub.StandardOutput.ReadLine() ?? "");

            Check("a detector's first line over a real pipe is its handshake",
                hello.Kind == AnswerKind.Ready, hello.Ready?.Describe() ?? hello.Complaint);

            var frame = new byte[w * h * 3];
            var answers = 0;
            var detections = 0;

            for (var i = 0; i < frames; i++)
            {
                stub.StandardInput.BaseStream.Write(frame);
                stub.StandardInput.BaseStream.Flush();

                var answer = DetectorProtocol.Parse(stub.StandardOutput.ReadLine() ?? "");
                if (answer.Kind != AnswerKind.Detections) break;

                answers++;
                detections += answer.Detections.Count;
            }

            Check($"{frames} frames in, {answers} answers out",
                answers == frames, $"{detections} detections across them");
        }
        finally
        {
            try { stub.StandardInput.Close(); } catch { }
            try { if (!stub.WaitForExit(2000)) stub.Kill(entireProcessTree: true); } catch { }
        }
    }

    /// <summary>
    /// Pulling the commit out of an informational version.
    ///
    /// <para>Pinned as a parser rather than by asserting that <i>this</i> build is stamped,
    /// deliberately. A check that demanded a stamp would fail on any source copy with no git
    /// history - every developer machine that got the code without a repository - and a check
    /// that fails where nothing is wrong is one people learn to skip. The product reports
    /// unstamped where somebody is looking instead, the same way <c>FfmpegProbe.ForAService</c>
    /// reports null off Windows rather than failing.</para>
    /// </summary>
    private static void AVersionStringIsReadRatherThanAssumed()
    {
        var real = Build.Parse("1.0.0+1d5acb62901961a7da51e28d00356f4a9320e56b");
        Check("a stamped version yields the commit, and the short form a person writes",
            real is { Commit: "1d5acb62901961a7da51e28d00356f4a9320e56b", Dirty: false }
            && real.Short == "1d5acb6", real.Describe());

        // The shape a build with no git history produces. It must read as "does not know" and
        // never as a version that agrees with something.
        var bare = Build.Parse("1.0.0");
        Check("a version with no commit in it is unstamped rather than invented",
            bare is { Stamped: false, Dirty: false });

        Check("nothing at all is unstamped rather than an exception",
            !Build.Parse(null).Stamped && !Build.Parse("").Stamped);

        var dirty = Build.Parse("1.0.0+0c5ad54fec03e37fff512fe668618fcb8f4985b5.dirty");
        Check("the dirty marker is read off the metadata and does not corrupt the commit",
            dirty is { Dirty: true, Commit: "0c5ad54fec03e37fff512fe668618fcb8f4985b5" }
            && dirty.Short == "0c5ad54");

        // A toolchain that starts writing something else here must read as unstamped rather than
        // have a branch name printed beside the word "commit".
        Check("metadata that is not a hex sha is not reported as one",
            !Build.Parse("1.0.0+release-candidate").Stamped
            && !Build.Parse("1.0.0+abc").Stamped
            && !Build.Parse("1.0.0+").Stamped);

        Check("a dirty build with unreadable metadata is still known to be dirty",
            Build.Parse("1.0.0+not-a-sha.dirty") is { Stamped: false, Dirty: true });

        Check("an unstamped build still describes itself rather than rendering blank",
            bare.Describe().Length > 0 && bare.Describe() != real.Describe());
    }

    /// <summary>
    /// The one judgement in this: whether two builds are certainly the same code.
    ///
    /// <para>It is only ever asked to decide whether a deploy would change something, so the
    /// direction that must never be guessed is "no change". A build that cannot prove what it
    /// contains therefore matches nothing, <b>including an identical copy of itself</b> - which
    /// looks pedantic written down and is the whole point: two dirty builds of one commit are two
    /// different sets of uncommitted edits as far as anything here can tell.</para>
    /// </summary>
    private static void ABuildThatCannotSayWhatItContainsMatchesNothing()
    {
        var a = new BuildStamp("1d5acb62901961a7da51e28d00356f4a9320e56b", false);
        var b = new BuildStamp("0c5ad54fec03e37fff512fe668618fcb8f4985b5", false);

        Check("two clean builds of one commit are the same code",
            a.SameCodeAs(a with { }));

        Check("two clean builds of different commits are not",
            !a.SameCodeAs(b) && !b.SameCodeAs(a));

        var dirty = a with { Dirty = true };
        Check("a dirty build never matches, not even the clean build of its own commit",
            !dirty.SameCodeAs(a) && !a.SameCodeAs(dirty));

        Check("a dirty build does not even match itself",
            !dirty.SameCodeAs(dirty with { }));

        var unstamped = new BuildStamp(null, false);
        Check("an unstamped build matches nothing, including another unstamped one",
            !unstamped.SameCodeAs(unstamped with { }) && !unstamped.SameCodeAs(a)
            && !a.SameCodeAs(unstamped));
    }

    /// <summary>
    /// Comparing what is running against what is asking - the deploy question.
    ///
    /// <para>The check worth reading is the third one. Everywhere else in this codebase a field an
    /// older recorder did not report is treated as saying nothing, because there it meant "may
    /// well be doing the right thing and unable to mention it". This field is written by every
    /// recorder that has it, so its absence is <b>evidence</b>: the process predates it, therefore
    /// the code differs. Reading that as "nothing to say" would hide the exact state this exists
    /// to catch, on every site that has not yet deployed it - which is every site.</para>
    /// </summary>
    private static void ARecorderThatDoesNotSayIsNotARecorderThatAgrees()
    {
        var mine = new BuildStamp("1d5acb62901961a7da51e28d00356f4a9320e56b", false);
        var other = new BuildStamp("0c5ad54fec03e37fff512fe668618fcb8f4985b5", false);

        Check("a recorder running this build is agreed with, and not worth saying",
            Build.Compare(mine, mine with { }) is
                { Agreement: BuildAgreement.Same, WorthSaying: false });

        var differs = Build.Compare(mine, other);
        Check("a recorder running a different build is named, and both commits are in the note",
            differs is { Agreement: BuildAgreement.Differs, WorthSaying: true }
            && differs.Note.Contains("0c5ad54") && differs.Note.Contains("1d5acb6"),
            differs.Note);

        var unnamed = Build.Compare(mine, null);
        Check("a recorder that reported no build at all is older, and that is evidence not silence",
            unnamed is { Agreement: BuildAgreement.OlderUnnamed, WorthSaying: true });

        Check("an unprovable comparison is reported rather than rounded to agreement",
            Build.Compare(mine with { Dirty = true }, mine) is
                { Agreement: BuildAgreement.Unprovable, WorthSaying: true }
            && Build.Compare(mine, mine with { Dirty = true }) is
                { Agreement: BuildAgreement.Unprovable }
            && Build.Compare(new BuildStamp(null, false), mine) is
                { Agreement: BuildAgreement.Unprovable });

        Check("no recorder at all is its own answer and is not an alarm",
            Build.CompareTo(null) is
                { Agreement: BuildAgreement.NotRunning, WorthSaying: false });
    }

    /// <summary>
    /// A process this account may see and may not price.
    ///
    /// <para>Pinned on the record rather than by measuring a real process, because the fault was
    /// never in the reading - it was that an unpriced process had nowhere to be. <c>CpuSeconds</c>
    /// was not nullable, so the only thing <c>Measure</c> could do with a refused
    /// <c>TotalProcessorTime</c> was throw, and the caller's catch filed it under "it exited". The
    /// property that stops that recurring is that the type can hold the answer at all, and that
    /// the total says when it is missing something.</para>
    /// </summary>
    private static void AProcessCanBeSeenAndNotPriced()
    {
        var now = DateTimeOffset.Now;

        ProcessSample Proc(string name, int pid, double? cpuSeconds, double? percent) =>
            new(name, pid, 100_000_000, 90_000_000, 500, 30, cpuSeconds, now)
            { CpuPercent = percent };

        MachineSample With(params ProcessSample[] processes) =>
            new(now, "host", "os", 24, TimeSpan.FromHours(1),
                new MemorySample(0, 0), processes.ToList(), 0, 0,
                new ConnectionSample(0, [], 0), [], null)
            { HostCpuPercent = 10.0 };

        // The site this was found on: an ordinary console, a recorder and a web app owned by
        // SYSTEM, and the CLI that asked.
        var mixed = With(
            Proc("OpenTrueView.Probe", 19220, null, null),
            Proc("OpenTrueView.Probe", 10796, 3.0, 4.8),
            Proc("OpenTrueView.Web", 9896, null, null));

        Check("a process whose processor time is refused is still reported",
            mixed.Processes.Count == 3);

        Check("and is counted as unpriced rather than as idle",
            mixed.UnpricedProcesses == 2);

        // The half that made the old number wrong under the same name: a sum over what could be
        // read, labelled as what OpenTrueView is using.
        Check("the total is still offered, because two thirds of an answer beats none",
            mixed.CpuPercent is { } p && Math.Abs(p - 4.8) < 0.001);

        var everything = With(
            Proc("OpenTrueView.Probe", 19220, 900.0, 20.0),
            Proc("OpenTrueView.Probe", 10796, 3.0, 4.8));

        Check("a console that can price everything says nothing about unpriced processes",
            everything.UnpricedProcesses == 0);

        Check("and its total is the sum of all of them",
            everything.CpuPercent is { } q && Math.Abs(q - 24.8) < 0.001);

        // Nothing readable at all must stay null rather than collapsing to zero - "not measured"
        // and "idle" have to draw differently, which is the rule CpuPercent already states.
        var none = With(
            Proc("OpenTrueView.Probe", 19220, null, null),
            Proc("OpenTrueView.Web", 9896, null, null));

        Check("a sample that could price nothing reports no total rather than zero",
            none.CpuPercent is null && none.UnpricedProcesses == 2);
    }

    /// <summary>
    /// The object-detector block: what a save moved, and that all of it needs a restart.
    ///
    /// <para><b>The check that matters is the last one.</b> None of these keys is in
    /// <see cref="LiveTunable.Keys"/> - they cannot be, because that table's own check drives
    /// every key it holds through the real <c>config set</c> and this block is set by
    /// <c>config ai</c> instead. So they rely on <see cref="LiveTunable.EffectOf(string)"/>
    /// falling through to <see cref="SettingEffect.NeedsRestart"/> for a key it does not know.
    /// That fallback is the safe direction and it is load-bearing here, so it is pinned: if
    /// somebody ever makes it fall through to Live, this panel goes back to telling a site a
    /// change is in force when the recorder has never heard of it.</para>
    /// </summary>
    private static void EveryObjectDetectorKeyNeedsARestart()
    {
        var before = new AiOptions
        {
            Command = "python.exe", Arguments = "detect.py", Classes = ["person", "car"],
            Confidence = 0.4, Width = 640, Height = 360, Fps = 2, WindowSeconds = 3
        };

        Check("a save that moved nothing says nothing",
            SettingChanges.BetweenAi(before, before with { }).Count == 0);

        // The change this site actually made: one class dropped from the list.
        var fewer = SettingChanges.BetweenAi(before, before with { Classes = ["person"] });
        Check("dropping a class is reported as the class list moving",
            fewer.Count == 1 && fewer[0] == "aiClasses", string.Join(", ", fewer));

        // A record with an array member compares it by reference, which would make every save
        // look like a change - the trap TriggerFilter already met once.
        Check("re-stating the same classes is not a change",
            SettingChanges.BetweenAi(before, before with { Classes = ["person", "car"] }).Count == 0);

        Check("the frame size is one key rather than two, because it is one field on the panel",
            SettingChanges.BetweenAi(before, before with { Width = 416, Height = 416 }) is ["aiFrameSize"]);

        Check("switching the tier off is reported, not treated as nothing",
            SettingChanges.BetweenAi(before, null) is ["aiDetector"]
            && SettingChanges.BetweenAi(null, before) is ["aiDetector"]);

        Check("no detector before or after is silence",
            SettingChanges.BetweenAi(null, null).Count == 0);

        var everything = SettingChanges.BetweenAi(before, before with
        {
            Command = "other.exe", Arguments = "x", Classes = ["dog"], Confidence = 0.9,
            Width = 1, Height = 2, Fps = 9, WindowSeconds = 99
        });
        Check("every field of the block has a name of its own",
            everything.Count == 7, string.Join(", ", everything));

        // THE ONE THAT KEEPS THIS HONEST. These are not in LiveTunable.Keys and must never
        // resolve to Live by the fallback.
        var live = everything.Where(LiveTunable.IsLive).ToList();
        Check("not one object-detector key resolves to live - SubjectWindow is built once, at plan time",
            live.Count == 0, live.Count == 0 ? null : string.Join(", ", live));

        Check("and none of them is in the table, which is what makes the fallback load-bearing",
            everything.All(k => !LiveTunable.Keys.ContainsKey(k.ToLowerInvariant())));
    }

    // ------------------------------------------------------------ indexing a closed clip
    //
    // The remux itself is ffmpeg's work and is verified by recording (see the commit that added
    // it); what is pinned here is everything around it - the parts whose failure would be silent.
    // None of these checks launches ffmpeg, so they pass on a machine that does not have one,
    // exactly as the build-stamp checks pass on a source copy with no git.

    /// <summary>
    /// The thumbnail is taken at the TRIGGER, and getting that wrong is invisible.
    ///
    /// <para>A thumbnail of the wrong moment still looks like a thumbnail. Frame zero of every
    /// clip is a scene where nothing has happened yet - that is what pre-roll is - so a fallback
    /// that quietly won would make every card in the archive look identical, and nobody would
    /// read that as a fault.</para>
    /// </summary>
    private static void TheThumbnailIsTakenAtTheTrigger()
    {
        Check("the thumbnail is taken at the trigger, not at the start",
            ClipThumbnail.MomentFor(10.345, 40.366) == 10.345);

        // A clip cut short at shutdown can carry a sidecar naming a moment the file never
        // reaches. Seeking past the end returns no frame at all, not the last one.
        Check("a trigger past the end of the clip falls back rather than seeking off it",
            ClipThumbnail.MomentFor(95, 40) == 1);

        Check("a trigger in the last half second falls back too",
            ClipThumbnail.MomentFor(39.9, 40) == 1);

        // No sidecar: 0 for both. One second in beats frame zero, which is always pre-roll.
        Check("a clip with no index entry still gets a moment past its first frame",
            ClipThumbnail.MomentFor(0, 40) == 1);

        // A clip shorter than the fallback must not be seeked past its own end either.
        Check("a very short clip is taken from its first frame",
            ClipThumbnail.MomentFor(0, 1.5) == 0);

        // Pinned because -ss AFTER -i decodes everything up to the seek point, which on a 4K
        // HEVC clip is seconds rather than a quarter of one - and it is the difference between
        // this being affordable at close time and not.
        var args = ClipThumbnail.Arguments(@"V:\x\clip.mp4", 10.345);

        Check("the thumbnail seeks before the input, not after",
            args.IndexOf("-ss", StringComparison.Ordinal) < args.IndexOf("-i ", StringComparison.Ordinal),
            args);

        Check("the thumbnail asks for exactly one frame at the shared width",
            args.Contains("-frames:v 1") && args.Contains($"scale={ClipThumbnail.Width}:-2"),
            args);

        // Invariant culture: a machine with a comma decimal separator would hand ffmpeg
        // "-ss 10,345", which it reads as 10 seconds and silently drops the fraction.
        Check("the seek time is written with a dot whatever the machine's locale",
            args.Contains("-ss 10.345"), args);

        Check("the thumbnail lives beside its clip, so retention takes both",
            ClipThumbnail.PathFor(@"V:\x\clip.mp4") == @"V:\x\clip.mp4.jpg");
    }

    private static void TheRemuxTempCanNeverBeListedAsAClip()
    {
        var temp = ClipRemux.TempPathFor(Path.Combine("cam-22", "2026-08-24", "clip.mp4"));

        Check("the temp never ends in .mp4, so the archive can never list a half-written remux",
            !temp.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) &&
            temp.EndsWith(ClipRemux.TempSuffix, StringComparison.Ordinal), temp);
    }

    private static void TheRemuxIsAStreamCopyAndNothingElse()
    {
        var args = ClipRemux.Arguments("in.mp4", "out.remux.tmp", "mp4");

        Check("the command is a stream copy into an explicitly named container",
            args.Contains(" -c copy ") && args.Contains(" -f mp4 "), args);

        // The tripwire against somebody 'improving' this into a transcode: the no-transcode rule
        // governs the recording path, and this rewrite is part of it.
        Check("and no encoder can ever appear in it",
            !args.Contains("libx26") && !args.Contains("-c:v") && !args.Contains("-c:a"), args);
    }

    private static void AHeldClipIsNeverRewritten()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(root);

            var held = Path.Combine(root, "held.mp4");
            var free = Path.Combine(root, "free.mp4");
            File.WriteAllBytes(held, new byte[64]);
            File.WriteAllBytes(free, new byte[64]);
            Holds.Place(held, "selftest", "selftest");

            Check("a clip on legal hold is left byte-for-byte as recorded",
                !ClipRemux.ShouldRemux(held));
            Check("the clip beside it, unheld, is fair game",
                ClipRemux.ShouldRemux(free));
            Check("and a clip that no longer exists is nothing to rewrite",
                !ClipRemux.ShouldRemux(Path.Combine(root, "gone.mp4")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static void AnUnreadableRemuxNeverReplacesTheClip()
    {
        Check("a rewrite whose length cannot be read fails, however many bytes are on disk",
            !ClipRemux.PlausibleOutput(null, 63.296, 60.0));
        Check("zero fails too - an unreadable file measures zero on both sides of any comparison",
            !ClipRemux.PlausibleOutput(0, 63.296, 60.0));
        Check("half the clip is not the clip",
            !ClipRemux.PlausibleOutput(31.6, 63.296, 60.0));
        Check("the original's own duration, within muxer rounding, passes",
            ClipRemux.PlausibleOutput(63.296, 63.296, 60.0));

        // The measured case that broke the first version of this check: cam-25's file reads
        // 63.3s off its own RTP-derived samples while the recorder's wall clock said 60.0. Same
        // samples in the rewrite, so file-against-file is exact where file-against-wall-clock
        // refused a perfectly good remux.
        Check("a Reolink's media clock disagreeing with the wall clock is not a failed rewrite",
            ClipRemux.PlausibleOutput(63.296, 63.296, 60.04));
        Check("with no original to compare, the wall clock is trusted only loosely",
            ClipRemux.PlausibleOutput(63.296, null, 60.04) &&
            !ClipRemux.PlausibleOutput(30.0, null, 60.04));
        Check("and with neither, nothing can vouch for the rewrite, so the original is kept",
            !ClipRemux.PlausibleOutput(63.296, null, null));
    }

    private static void TheSwapPutsTheRemuxInPlaceAndCleansUp()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(root);

            var clip = Path.Combine(root, "clip.mp4");
            var temp = ClipRemux.TempPathFor(clip);
            File.WriteAllText(clip, "fragmented");
            File.WriteAllText(temp, "indexed");

            var swapped = ClipRemux.Swap(temp, clip);

            Check("the remux takes the clip's place under the clip's own name",
                swapped && File.ReadAllText(clip) == "indexed");
            Check("and the temp is gone",
                !File.Exists(temp));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static void ASwapOntoAMissingClipGivesUpCleanly()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(root);

            // The clip was deleted between close and remux - retention, or a person. The swap
            // must not resurrect it under the old name from the temp.
            var clip = Path.Combine(root, "clip.mp4");
            var temp = ClipRemux.TempPathFor(clip);
            File.WriteAllText(temp, "indexed");

            var swapped = ClipRemux.Swap(temp, clip);

            Check("a clip deleted before the swap stays deleted",
                !swapped && !File.Exists(clip));
            Check("and the orphaned temp is cleaned up rather than left for a fortnight",
                !File.Exists(temp));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    /// <summary>[size][fourcc][zero payload] per box - the top-level shape and nothing else.</summary>
    private static byte[] Mp4Boxes(params (string Type, int PayloadLength)[] boxes)
    {
        using var ms = new MemoryStream();

        foreach (var (type, payload) in boxes)
        {
            var size = (uint)(payload + 8);
            ms.Write([(byte)(size >> 24), (byte)(size >> 16), (byte)(size >> 8), (byte)size]);
            ms.Write(System.Text.Encoding.ASCII.GetBytes(type));
            ms.Write(new byte[payload]);
        }

        return ms.ToArray();
    }

    private static void TheFragmentedFormIsReadOffTheFileItself()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(root);

            var frag = Path.Combine(root, "frag.mp4");
            File.WriteAllBytes(frag, Mp4Boxes(("ftyp", 8), ("moov", 120), ("moof", 64), ("mdat", 256)));

            var flat = Path.Combine(root, "flat.mp4");
            File.WriteAllBytes(flat, Mp4Boxes(("ftyp", 8), ("moov", 400), ("mdat", 4096)));

            // A power cut mid-write: the mdat header claims 100 KB the file does not have. The
            // moof before it is what decides, so the truncation does not hide the file's form.
            var cut = Path.Combine(root, "cut.mp4");
            File.WriteAllBytes(cut,
                Mp4Boxes(("ftyp", 8), ("moov", 120), ("moof", 64), ("mdat", 100_000)).Take(300).ToArray());

            var junk = Path.Combine(root, "junk.mp4");
            File.WriteAllBytes(junk, new byte[300]);

            Check("a recorder-shaped file, moofs at the top level, reads as fragmented",
                ClipRemux.IsFragmented(frag));
            Check("an indexed rewrite, no moofs, does not",
                !ClipRemux.IsFragmented(flat));
            Check("a clip truncated by the power cut itself still reads as fragmented",
                ClipRemux.IsFragmented(cut));
            Check("junk answers false - unsure means leave it alone",
                !ClipRemux.IsFragmented(junk));
            Check("and so does a file that is not there",
                !ClipRemux.IsFragmented(Path.Combine(root, "gone.mp4")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static void TheSurveyKnowsWhatToFixAndWhatToLeave()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");

        try
        {
            var config = new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = root },
                Cameras = { new CameraConfig { Id = "cam-22", Host = "192.168.20.22" } }
            };

            var day = DateTime.Today.ToString("yyyy-MM-dd");
            var dir = Path.Combine(root, "cam-22", day);
            Directory.CreateDirectory(dir);

            var fragmented = Mp4Boxes(("ftyp", 8), ("moov", 120), ("moof", 64), ("mdat", 256));
            var indexed = Mp4Boxes(("ftyp", 8), ("moov", 400), ("mdat", 4096));
            var old = DateTime.UtcNow.AddHours(-1);

            void Put(string name, byte[] bytes, bool aged)
            {
                var p = Path.Combine(dir, name);
                File.WriteAllBytes(p, bytes);
                if (aged) File.SetLastWriteTimeUtc(p, old);
            }

            Put("wants.mp4", fragmented, aged: true);
            Put("fresh.mp4", fragmented, aged: false);      // being written this minute
            Put("held.mp4", fragmented, aged: true);
            Put("done.mp4", indexed, aged: true);
            Holds.Place(Path.Combine(dir, "held.mp4"), "selftest", "selftest");

            // A camera nothing configured - the rule retention already follows: what is not
            // configured is not touched, and certainly not rewritten.
            var strangerDir = Path.Combine(root, "cam-99", day);
            Directory.CreateDirectory(strangerDir);
            File.WriteAllBytes(Path.Combine(strangerDir, "x.mp4"), fragmented);

            var survey = ClipRemux.Survey(config, firstDay: null, camera: null, DateTimeOffset.UtcNow);
            var wants = survey.Where(e => e.Wants).ToList();

            Check("exactly one clip wants fixing - fragmented, unheld, and not being written",
                wants.Count == 1 && Path.GetFileName(wants[0].Path) == "wants.mp4",
                string.Join(" ", wants.Select(w => Path.GetFileName(w.Path))));
            Check("the clip written this minute is left to its own close",
                survey.Single(e => e.Path.EndsWith("fresh.mp4")).Open);
            Check("the held clip is fragmented and still not touched",
                survey.Single(e => e.Path.EndsWith("held.mp4")) is { Fragmented: true, Wants: false });
            Check("the indexed clip is recognised as already done",
                !survey.Single(e => e.Path.EndsWith("done.mp4")).Fragmented);
            Check("and an unconfigured camera's folder is not even looked at",
                survey.All(e => e.Camera == "cam-22"), $"{survey.Count} entries");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static void AFailedRemuxLeavesTheOriginalExactlyAsItWas()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opentrueview-selftest-{Guid.NewGuid():N}");
        var realExe = ClipRemux.Executable;

        try
        {
            Directory.CreateDirectory(root);

            var clip = Path.Combine(root, "clip.mp4");
            var original = new byte[512];
            new Random(42).NextBytes(original);
            File.WriteAllBytes(clip, original);

            // An ffmpeg that cannot be started at all - the SYSTEM-without-a-PATH shape, driven
            // through the real queue and the real worker rather than by calling internals.
            ClipRemux.Executable = "opentrueview-selftest-no-such-ffmpeg";

            var messages = new List<string>();
            ClipRemux.Enqueue(clip, TimeSpan.FromSeconds(30), m => { lock (messages) messages.Add(m); });
            ClipRemux.DrainAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();

            Check("the fragmented original is byte-for-byte untouched",
                File.ReadAllBytes(clip).AsSpan().SequenceEqual(original));
            Check("no temp is left behind",
                !File.Exists(ClipRemux.TempPathFor(clip)));

            lock (messages)
                Check("and it says the clip stays fragmented rather than failing in silence",
                    messages.Any(m => m.Contains("stays fragmented")),
                    string.Join(" | ", messages));
        }
        finally
        {
            ClipRemux.Executable = realExe;
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    // -------------------------------------------------------------- reading a picture

    /// <summary>A JPEG frame header carrying cam-17's real main-stream size, hand-built.</summary>
    private static byte[] JpegWithSof(byte sofMarker, int width, int height, bool app0First = false)
    {
        var bytes = new List<byte> { 0xFF, 0xD8 };

        if (app0First)
        {
            // An APP0 the walker has to step over, the way every real camera JPEG starts.
            bytes.AddRange(new byte[] { 0xFF, 0xE0, 0x00, 0x10 });
            bytes.AddRange("JFIF\0"u8.ToArray());
            bytes.AddRange(new byte[9]);
        }

        bytes.AddRange(new byte[]
        {
            0xFF, sofMarker, 0x00, 0x11, 0x08,
            (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width,
            0x03, 0x01, 0x22, 0x00, 0x02, 0x11, 0x01, 0x03, 0x11, 0x01,
            0xFF, 0xD9
        });

        return bytes.ToArray();
    }

    private static void AJpegStatesItsOwnDimensions()
    {
        Check("a baseline JPEG's frame header yields its size",
            JpegImage.Dimensions(JpegWithSof(0xC0, 4096, 1944)) == (4096, 1944));

        Check("a progressive one (SOF2) yields it too",
            JpegImage.Dimensions(JpegWithSof(0xC2, 1024, 480)) == (1024, 480));

        Check("an APP0 segment in front is stepped over, not read as the frame",
            JpegImage.Dimensions(JpegWithSof(0xC0, 3840, 2160, app0First: true)) == (3840, 2160));
    }

    private static void WhatIsNotAJpegHasNoDimensions()
    {
        Check("null and empty answer null",
            JpegImage.Dimensions(null) is null && JpegImage.Dimensions([]) is null);

        Check("a PNG magic answers null rather than misreading",
            JpegImage.Dimensions([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A]) is null);

        Check("a JPEG truncated inside its frame header answers null",
            JpegImage.Dimensions([0xFF, 0xD8, 0xFF, 0xC0, 0x00, 0x11, 0x08, 0x07]) is null);

        Check("a scan with no frame header before it answers null",
            JpegImage.Dimensions([0xFF, 0xD8, 0xFF, 0xDA, 0x00, 0x02, 0x00, 0x00]) is null);
    }

    /// <summary>
    /// The judgement behind the expanded view's stream grab, pinned with cam-17's own numbers:
    /// its JPEG encoder tops out at 1024x480 while it records 4096x1944, so its "main stream"
    /// snapshot was a quarter of the detail the camera has. The rule has to be *far* under -
    /// a snapshot merely a little under the recorded width must not cost an RTSP session
    /// against a camera that is also recording.
    /// </summary>
    private static void ASnapshotFarUnderTheRecordedWidthUndersells()
    {
        Check("cam-17's 1024 snapshot of a 4096 stream undersells",
            JpegImage.Undersells(1024, 4096));

        Check("a snapshot at the recorded width does not",
            !JpegImage.Undersells(2560, 2560));

        Check("a snapshot a little under does not - those pixels are not worth a session",
            !JpegImage.Undersells(3840, 4096));

        Check("exactly half still undersells, and just over half does not",
            JpegImage.Undersells(2048, 4096) && !JpegImage.Undersells(2049, 4096));

        Check("an unknown size on either side never asks for a session",
            !JpegImage.Undersells(0, 4096) && !JpegImage.Undersells(1024, 0));
    }

    /// <summary>
    /// The other axis of the sign-in throttle, for the exposed port: the per-account one is
    /// blind to an attacker spraying one password across many names, and this is the counter
    /// that can see it. The differences from the account throttle are the properties pinned
    /// here, because each was a decision: a rolling window rather than a ratchet, loopback
    /// exempt, v6 limited by /64, and memory bounded against address spray.
    /// </summary>
    private static void AnAddressThatKeepsFailingIsRefusedHoweverManyNamesItTries()
    {
        var now = new DateTimeOffset(2026, 8, 25, 12, 0, 0, TimeSpan.Zero);
        var throttle = new AddressThrottle(() => now);
        var scanner = System.Net.IPAddress.Parse("203.0.113.7");
        var neighbour = System.Net.IPAddress.Parse("203.0.113.8");

        for (var i = 0; i < AddressThrottle.Grace - 1; i++) throttle.Failed(scanner);
        Check("under the window's limit, an address may still try",
            throttle.Blocked(scanner) is null);

        throttle.Failed(scanner);
        Check("at the limit it is refused, and the wait is until the oldest failure ages out",
            throttle.Blocked(scanner) is { } wait && wait == AddressThrottle.Window);

        Check("a different address is untouched by it", throttle.Blocked(neighbour) is null);

        now += AddressThrottle.Window + TimeSpan.FromSeconds(1);
        Check("the window is rolling, so a quiet spell clears it by itself",
            throttle.Blocked(scanner) is null);

        // Loopback, in all three spellings a socket produces.
        foreach (var spelling in new[] { "127.0.0.1", "::1", "::ffff:127.0.0.1" })
        {
            var local = System.Net.IPAddress.Parse(spelling);
            for (var i = 0; i < AddressThrottle.Grace * 2; i++) throttle.Failed(local);
            Check($"loopback as {spelling} is never limited", throttle.Blocked(local) is null);
        }

        // IPv6 comes with a subnet per caller, so the bucket is the /64.
        var v6A = System.Net.IPAddress.Parse("2001:db8:1:2::10");
        var v6B = System.Net.IPAddress.Parse("2001:db8:1:2:ffff::9");
        var v6Other = System.Net.IPAddress.Parse("2001:db8:1:3::10");
        for (var i = 0; i < AddressThrottle.Grace; i++) throttle.Failed(v6A);
        Check("two v6 addresses in one /64 share a bucket - a per-address limit on v6 limits nothing",
            throttle.Blocked(v6B) is not null);
        Check("a different /64 does not", throttle.Blocked(v6Other) is null);

        Check("a v4-mapped v6 spelling lands in the v4 address's own bucket",
            AddressThrottle.KeyFor(System.Net.IPAddress.Parse("::ffff:203.0.113.7")) ==
            AddressThrottle.KeyFor(scanner));

        // A scanner cycling source addresses must not grow the dictionary without bound.
        var spray = new AddressThrottle(() => now);
        for (var i = 0; i < AddressThrottle.MaxTracked + 500; i++)
            spray.Failed(new System.Net.IPAddress([10, 0, (byte)(i / 256), (byte)(i % 256)]));
        Check("address spray cannot grow the memory past its cap",
            spray.TrackedCount <= AddressThrottle.MaxTracked,
            $"{spray.TrackedCount} tracked");
    }

    /// <summary>
    /// A web boot entry that carries its binding, so an exposed port survives a reboot instead
    /// of living in somebody's console. The refusals matter more than the arguments: an entry is
    /// created once and runs unattended for ever, so a binding the app would refuse at start-up
    /// is a task that fails at every boot on a site that looks exactly like one where nothing
    /// was installed - which is the shape this project has met four times.
    /// </summary>
    private static void ABootEntryCarriesItsBindingAndRefusesOneThatWouldNotStart()
    {
        var admin = new Users().With(Account("camera", "an-administrators-passphrase", UserRole.Admin));
        var nobody = new Users();

        var (site, siteRefusals) = Autostart.WebArguments(
            ["https://127.0.0.1:5443"], [], admin);
        Check("a loopback site binding is carried as --urls and refused by nothing",
            site == "--urls \"https://127.0.0.1:5443\"" && siteRefusals.Count == 0);

        var (both, bothRefusals) = Autostart.WebArguments(
            ["http://127.0.0.1:5087"], ["https://0.0.0.0:5444"], admin);
        Check("a loopback site plus an exposed API binding is carried whole and starts",
            both == "--urls \"http://127.0.0.1:5087\" --api-urls \"https://0.0.0.0:5444\"" &&
            bothRefusals.Count == 0);

        Check("the value is quoted, so a listen url can never be split by a space",
            both.Contains("\"https://0.0.0.0:5444\""));

        // Each refusal is the rule that would have fired at start-up, running here instead.
        Check("plain HTTP off loopback is refused at install rather than at every boot",
            Autostart.WebArguments([], ["http://0.0.0.0:5444"], admin).Refusals
                .Any(r => r.Contains("in the clear")));

        Check("an exposed binding with no account is refused the same way",
            Autostart.WebArguments([], ["https://0.0.0.0:5444"], nobody).Refusals
                .Any(r => r.Contains("no accounts")));

        Check("one port in both lists is refused - one socket cannot be both",
            Autostart.WebArguments(["https://0.0.0.0:5443"], ["https://0.0.0.0:5443"], admin)
                .Refusals.Any(r => r.Contains("cannot be both")));

        Check("something the server cannot listen on is refused before anything else looks at it",
            Autostart.WebArguments(["not a url"], [], admin).Refusals
                .Any(r => r.Contains("not something the server can listen on")));

        // No binding is the default, and it must stay the default: every entry installed before
        // this existed carries no arguments and serves loopback.
        Check("no binding given means no arguments, which is the loopback default",
            Autostart.WebArguments([], [], admin) is { Arguments: "", Refusals.Count: 0 });

        Check("a role carrying a binding is a copy, so the constant still arms the default",
            Autostart.Role.Web.WithArguments("--urls x").Arguments == "--urls x" &&
            Autostart.Role.Web.Arguments == "" &&
            Autostart.Role.Web.WithArguments("--urls x").Key == "web");

        // The binding has to reach the registered task, not merely be computed. Read off the XML
        // that would be registered rather than by registering it: installing needs elevation and
        // rewrites this host's own boot entry, which a test run has no business doing.
        var xml = Autostart.TaskXml(
            Autostart.Role.Web.WithArguments(both), @"C:\Program Files\OpenTrueView\OpenTrueView.Web.exe",
            "S-1-5-18", atLogon: false);

        // The quotes stay literal quotes: Arguments is element content, where XML escapes only
        // &, < and >. That is what makes the quoting survive into the real command line, which
        // is the whole reason the value is quoted in the first place.
        Check("the binding is what the registered task would actually run, quotes intact",
            xml.Contains("<Arguments>--urls \"http://127.0.0.1:5087\" " +
                         "--api-urls \"https://0.0.0.0:5444\"</Arguments>"));

        Check("and an entry with no binding still registers empty arguments, as every existing one has",
            Autostart.TaskXml(Autostart.Role.Web, @"C:\x\OpenTrueView.Web.exe", "S-1-5-18", false)
                .Contains("<Arguments></Arguments>"));
    }

    /// <summary>
    /// The API-only binding's door, which is what an internet scanner meets instead of a
    /// sign-in form. The properties pinned are the ones whose failure is silent: a cookie
    /// never opens it, the cookie-minting endpoints stay shut even to a valid token, a
    /// lookalike path does not slip past the prefix, and case tricks fail closed - routing
    /// matches paths case-insensitively, so the door has to as well.
    /// </summary>
    private static void AnApiOnlyBindingServesTheTokenCheckedApiAndNothingElse()
    {
        Check("a token-checked API call passes",
            ApiBinding.Allows("/api/clips", bearerAuthenticated: true));

        Check("who-am-I passes too - a phone asks it first",
            ApiBinding.Allows("/api/session", bearerAuthenticated: true));

        Check("without an authenticated Bearer, nothing passes - a cookie never opens this door",
            !ApiBinding.Allows("/api/clips", bearerAuthenticated: false));

        Check("a page is refused even to a valid token - the binding serves no site",
            !ApiBinding.Allows("/settings.html", bearerAuthenticated: true));

        Check("a lookalike path does not slip past the prefix",
            !ApiBinding.Allows("/apiary/clips", bearerAuthenticated: true));

        Check("case tricks fail closed in both directions",
            ApiBinding.Allows("/API/clips", bearerAuthenticated: true) &&
            !ApiBinding.Allows("/Api/Session/SignIn", bearerAuthenticated: true));

        Check("every cookie-minting endpoint is shut even to a valid token",
            ApiBinding.CookieOnlyPaths.All(p => !ApiBinding.Allows(p, bearerAuthenticated: true)));

        Check("one port in both lists is a refusal - one socket cannot be both",
            ApiBinding.Refusals(["https://127.0.0.1:5443"], ["https://0.0.0.0:5443"]).Count == 1);

        Check("different ports start, including the wildcard forms Uri cannot read",
            ApiBinding.Refusals(["https://127.0.0.1:5443"], ["https://+:5444"]).Count == 0);

        Check("an api url whose port cannot be read is refused rather than unenforced",
            ApiBinding.Refusals(["https://127.0.0.1:5443"], ["not a url"]).Count == 1);
    }

    /// <summary>
    /// The QR encoder rests on two hand-typed tables - total codewords per version, and the
    /// level-M block structure - and a mistyped entry in either produces a symbol no scanner
    /// reads, silently. They are pinned against each other: every version's blocks must sum to
    /// exactly its total, and the alignment grid must start at 6 and end at size-7, which the
    /// standard fixes and typing does not.
    /// </summary>
    private static void TheTwoQrTablesAgreeWithEachOther()
    {
        var sums = true;
        var alignment = true;

        for (var v = 1; v <= 40; v++)
        {
            var (ec, g1B, g1D, g2B, g2D) = QrCode.BlocksM[v];
            if (g1B * (g1D + ec) + g2B * (g2D + ec) != QrCode.TotalCodewords[v]) sums = false;

            var positions = QrCode.AlignmentPositions[v];
            if (v == 1) { if (positions.Length != 0) alignment = false; }
            else if (positions[0] != 6 || positions[^1] != QrCode.SizeOf(v) - 7) alignment = false;
        }

        Check("every version's block structure sums to its total codewords", sums);
        Check("every version's alignment grid starts at 6 and ends at size-7", alignment);
    }

    /// <summary>
    /// The geometry checking the arithmetic: after the function patterns are placed, the zigzag
    /// must find exactly the module count the version's codewords and remainder bits need. The
    /// two sides come from different tables, so agreement on all forty versions is the placement
    /// and the codeword counts vouching for each other.
    /// </summary>
    private static void TheGeometryHasExactlyTheModulesTheCodewordsNeed()
    {
        var ok = true;
        for (var v = 1; v <= 40; v++)
        {
            var size = QrCode.SizeOf(v);
            var dark = new bool[size, size];
            var reserved = new bool[size, size];
            QrCode.PlaceFunctionPatterns(v, dark, reserved);

            var have = QrCode.DataOrder(size, reserved).Count();
            var need = QrCode.TotalCodewords[v] * 8 + QrCode.RemainderBits(v);
            if (have != need) { ok = false; break; }
        }

        Check("all forty versions have exactly the data modules their codewords need", ok);
    }

    /// <summary>
    /// The format and version words carry their own BCH error correction, and a scanner decodes
    /// them before anything else - get either wrong and the symbol reads as nothing at all. The
    /// pre-XOR format code must divide cleanly by its own generator with the five data bits
    /// intact, and all eight masks must produce distinct words.
    /// </summary>
    private static void FormatAndVersionBitsSurviveTheirOwnBch()
    {
        static int Remainder(int value, int generator, int genDegree)
        {
            for (var bit = 30; bit >= genDegree; bit--)
                if ((value & (1 << bit)) != 0) value ^= generator << (bit - genDegree);
            return value;
        }

        var formats = new HashSet<int>();
        var formatOk = true;
        for (var mask = 0; mask < 8; mask++)
        {
            var code = QrCode.FormatBits(mask) ^ 0b101010000010010;
            formats.Add(code);
            if (Remainder(code, 0b10100110111, 10) != 0) formatOk = false;
            if (code >> 10 != mask) formatOk = false; // level M is 00, so the data bits are the mask
        }
        Check("all eight format words are distinct and BCH-clean, with the mask readable back", formatOk && formats.Count == 8);

        var versions = new HashSet<int>();
        var versionOk = true;
        for (var v = 7; v <= 40; v++)
        {
            var code = QrCode.VersionBits(v);
            versions.Add(code);
            if (Remainder(code, 0b1111100100101, 12) != 0) versionOk = false;
            if (code >> 12 != v) versionOk = false;
        }
        Check("every version word is distinct and BCH-clean, with the version readable back", versionOk && versions.Count == 34);
    }

    /// <summary>
    /// A payload shaped exactly like a real pairing - hostname, port, 64-hex fingerprint, a
    /// token - encoded and decoded back through the symbol itself. ReadBack refuses any block
    /// whose Reed-Solomon syndromes are not zero, so this is also every block of the symbol
    /// checked as a codeword. It shares this file's traversal, so what it proves is
    /// self-consistency; that the traversal matches the standard was settled with an
    /// independent decoder in a browser.
    /// </summary>
    private static void APairingPayloadReadsBackExactly()
    {
        var payload = Pairing.PayloadFor(
            "mpms.aptcams.com", 5443,
            "6F:9C:96:77:ED:3F:28:3E:94:5A:9E:CA:D1:80:2A:45:C3:CE:36:1A:2D:C4:F3:80:E8:83:93:0D:CE:5E:59:2E",
            "otv_" + new string('A', 43));

        var symbol = QrCode.Encode(payload);

        Check("a real pairing payload needs version 7 or later, so the version word is exercised",
            symbol.Version >= 7, $"version {symbol.Version}");
        Check("the symbol is the size its version says",
            symbol.Size == 17 + 4 * symbol.Version);
        Check("the payload reads back byte for byte",
            QrCode.ReadBack(symbol) == payload);

        var svg = symbol.ToSvg();
        Check("the SVG carries the quiet zone and black on white, whatever the page theme",
            svg.Contains($"viewBox=\"0 0 {symbol.Size + 8} {symbol.Size + 8}\"") &&
            svg.Contains("fill=\"#fff\"") && svg.Contains("fill=\"#000\""));
    }

    /// <summary>
    /// The two shapes the pairing payload never takes: a handful of bytes (version 1, no version
    /// word, single block) and a thousand (a 16-bit length, both block groups, remainder bits).
    /// Both must survive the same round trip, or the encoder only works at the size it was
    /// written against.
    /// </summary>
    private static void AShortAndALongPayloadReadBackToo()
    {
        var shortText = "otv";
        var shortSymbol = QrCode.Encode(shortText);
        Check("three bytes fit version 1 and read back",
            shortSymbol.Version == 1 && QrCode.ReadBack(shortSymbol) == shortText);

        var longText = string.Concat(Enumerable.Range(0, 100).Select(i => $"host-{i:D3}.example "));
        var longSymbol = QrCode.Encode(longText);
        Check("a thousand-byte payload uses a two-group version and reads back",
            longSymbol.Version >= 20 && QrCode.ReadBack(longSymbol) == longText,
            $"version {longSymbol.Version}");
    }

    private static void TooMuchForAnyQrSymbolIsRefused()
    {
        Check("fourteen bytes is the last version-1 payload and fifteen is version 2",
            QrCode.VersionFor(14) == 1 && QrCode.VersionFor(15) == 2);

        var refused = false;
        try { QrCode.VersionFor(3000); }
        catch (ArgumentException) { refused = true; }
        Check("more than any symbol carries is refused rather than truncated", refused);
    }

    /// <summary>
    /// The payload is a wire contract with an app built outside this repository, so its exact
    /// shape is pinned - a key renamed in a tidy-up is a phone that pairs with nothing and says
    /// nothing about why.
    /// </summary>
    private static void ThePayloadIsTheContractThePhoneParses()
    {
        Check("version 1 of the payload is pinned byte for byte",
            Pairing.PayloadFor("mpms.aptcams.com", 5443, "6F:9C", "otv_abc") ==
            """{"otv":1,"host":"mpms.aptcams.com","port":5443,"fp":"6F9C","token":"otv_abc"}""");

        Check("the fingerprint travels without its colons - 64 characters, not 95",
            Pairing.CompactFingerprint("AB:CD:EF") == "ABCDEF");

        Check("a host carrying a scheme, a port or a path is refused",
            Pairing.Problems("https://x", 5443).Count > 0 &&
            Pairing.Problems("host:5443", 5443).Count > 0 &&
            Pairing.Problems("host/x", 5443).Count > 0);

        Check("a bare hostname and a sane port are not",
            Pairing.Problems("mpms.aptcams.com", 5443).Count == 0);

        Check("an empty host and an impossible port are",
            Pairing.Problems("", 5443).Count > 0 && Pairing.Problems("x.example", 0).Count > 0);
    }

    /// <summary>
    /// The movement path, pinned where its failures would be silent.
    ///
    /// <para>Two of these are tripwires rather than tests of logic. The direction map is one sign
    /// inversion away from a camera that pans the wrong way on every press, which nobody would
    /// read as a bug in a sign; and the nudge ceiling is the only thing standing between a lost
    /// client and a security camera that turns until it hits its own limit.</para>
    /// </summary>
    private static void MovementIsReadOffTheCameraAndBoundedWhenItIsSent()
    {
        // ---- the node, parsed out of a real camera's own reply ---------------------------
        //
        // cam-17's actual GetNodes body, trimmed. A hand-written fixture would agree with
        // whatever the parser happened to do; this is what the fleet really sends.
        var spaces = System.Xml.Linq.XElement.Parse(
            "<SupportedPTZSpaces xmlns=\"http://www.onvif.org/ver10/schema\">" +
            "<ContinuousPanTiltVelocitySpace>" +
            "<URI>http://www.onvif.org/ver10/tptz/PanTiltSpaces/VelocityGenericSpace</URI>" +
            "<XRange><Min>-1</Min><Max>1</Max></XRange>" +
            "<YRange><Min>-1</Min><Max>1</Max></YRange>" +
            "</ContinuousPanTiltVelocitySpace>" +
            "<AbsoluteZoomPositionSpace>" +
            "<URI>http://www.onvif.org/ver10/tptz/ZoomSpaces/PositionGenericSpace</URI>" +
            "<XRange><Min>0</Min><Max>1</Max></XRange>" +
            "</AbsoluteZoomPositionSpace>" +
            "</SupportedPTZSpaces>");

        var pt = OnvifDevice.AxisFrom(spaces, "ContinuousPanTiltVelocitySpace");
        var zoom = OnvifDevice.AxisFrom(spaces, "AbsoluteZoomPositionSpace");

        Check("an axis the camera describes is read with its range",
            pt is { Min: -1, Max: 1 } && zoom is { Min: 0, Max: 1 });

        Check("an axis the camera does not describe reads as absent, not as zero",
            OnvifDevice.AxisFrom(spaces, "ContinuousZoomVelocitySpace") is null);

        // ---- the locale trap ------------------------------------------------------------
        //
        // A velocity written as "0,5" under a comma-decimal locale is either a SOAP fault or a
        // number the camera reads as something else entirely. This project has already paid once
        // for a locale writing "-ss 10,345" into an ffmpeg command line.
        var was = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            // Built by cloning the invariant culture and changing its separator rather than by
            // asking for "de-DE" by name: this project runs with InvariantGlobalization on, so a
            // culture lookup by name throws outright. The property under test is the same either
            // way - a comma-decimal ambient culture must not reach the wire.
            var comma = (System.Globalization.CultureInfo)
                System.Globalization.CultureInfo.InvariantCulture.Clone();
            comma.NumberFormat.NumberDecimalSeparator = ",";
            System.Globalization.CultureInfo.CurrentCulture = comma;

            Check("a velocity is written invariant even under a comma-decimal locale",
                OnvifDevice.Num(0.5) == "0.5" && OnvifDevice.Num(-0.25) == "-0.25");

            Check("the move timeout is xs:duration, not a bare count of seconds",
                OnvifDevice.Duration(TimeSpan.FromSeconds(2.5)) == "PT2.5S");
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = was; }

        // ---- the direction map ----------------------------------------------------------
        //
        // Pinned per direction rather than as "left is negative", because the failure is one
        // inverted sign and it looks exactly like a camera wired backwards.
        Check("left and right are opposite, and neither touches tilt or zoom",
            CameraPtz.Velocity(PtzDirection.Left, 0.5) == (-0.5, 0, 0) &&
            CameraPtz.Velocity(PtzDirection.Right, 0.5) == (0.5, 0, 0));

        Check("up is positive tilt and down is negative, and neither touches pan",
            CameraPtz.Velocity(PtzDirection.Up, 0.5) == (0, 0.5, 0) &&
            CameraPtz.Velocity(PtzDirection.Down, 0.5) == (0, -0.5, 0));

        Check("zooming in and out moves only the zoom axis",
            CameraPtz.Velocity(PtzDirection.In, 0.5) == (0, 0, 0.5) &&
            CameraPtz.Velocity(PtzDirection.Out, 0.5) == (0, 0, -0.5));

        // ---- Reolink speaks 1..64, not 0..1 ---------------------------------------------
        //
        // Two speed vocabularies on one control is how somebody eventually sends 0.5 to a camera
        // that reads it as stopped.
        Check("a normalised speed is mapped into the camera's own 1..64 range",
            ReolinkPtz.Speed(1.0) == 64 && ReolinkPtz.Speed(0.5) == 32);

        Check("and a zero or a silly speed is clamped rather than sent",
            ReolinkPtz.Speed(0) >= 1 && ReolinkPtz.Speed(99) == 64 && ReolinkPtz.Speed(-1) == 64);

        // ---- the ceiling, which is the safety property ----------------------------------

        Check("one nudge may not run longer than the ceiling",
            CameraPtz.LongestNudge <= TimeSpan.FromSeconds(2));

        // ---- the switch -----------------------------------------------------------------

        var cam = new CameraConfig
        {
            Id = "cam-20", Name = "GARAGE DOOR 1", Host = "192.168.20.20",
            Username = "admin", Password = Secret.Plain("")
        };

        var off = new OpenTrueViewConfig { Cameras = { cam } };

        Check("movement is off unless somebody switched it on", !off.PtzEnabledFor(cam));

        Check("and a move is refused before a single packet reaches the camera, fatally",
            CameraPtz.RefuseMove(off, cam, atAConsole: true) is { Fatal: true });

        var on = new OpenTrueViewConfig
        {
            Cameras = { cam with { Tuning = new RecordingOverrides { PtzControl = true } } }
        };

        Check("switched on, nothing refuses it up front",
            CameraPtz.RefuseMove(on, on.Cameras[0], atAConsole: true) is null);

        // ---- the recorder does not read it ----------------------------------------------

        Check("moving a camera is nothing the recorder reads, so no restart applies it",
            LiveTunable.EffectOf("ptzControl") == SettingEffect.NotTheRecorder);

        // ---- reported once, which is the documented trap --------------------------------
        //
        // A field compared explicitly and left out of the catch-all's normalisation is reported
        // TWICE - once correctly and once as Unclassified, which resolves to NeedsRestart. That
        // shipped once already, on listenAudio and talkAudio, and was unreachable until a surface
        // existed that could move them.
        var plain = new CameraConfig { Id = "cam-20", Tuning = new RecordingOverrides() };

        var moved = SettingChanges.Between(
            plain,
            plain with { Tuning = new RecordingOverrides { PtzControl = true } });

        Check("moving only ptzControl reports exactly that key and nothing else",
            moved.Count == 1 && moved[0] == "ptzControl",
            string.Join(", ", moved));

        var powered = SettingChanges.Between(
            plain,
            plain with { Tuning = new RecordingOverrides { PtzPower = 3 } });

        Check("and moving only ptzPower reports exactly that key and nothing else",
            powered.Count == 1 && powered[0] == "ptzPower",
            string.Join(", ", powered));

        // ---- movement power -------------------------------------------------------------

        Check("power is nothing the recorder reads either, so no restart applies it",
            LiveTunable.EffectOf("ptzPower") == SettingEffect.NotTheRecorder);

        // The whole reason the built-in is 5: a fleet nobody has re-tuned must move exactly as it
        // did before this setting existed, so a deploy of it changes no behaviour by arriving.
        // That is the same rule the talkback and movement switches follow, and the number is the
        // one both halves have to agree on - which is why it is asserted rather than assumed.
        Check("the built-in power is what every move used before the setting existed",
            PtzPower.SpeedOf(RecordingDefaults.PtzPower) == CameraPtz.DefaultSpeed,
            $"power {RecordingDefaults.PtzPower} is {PtzPower.SpeedOf(RecordingDefaults.PtzPower)}, " +
            $"DefaultSpeed is {CameraPtz.DefaultSpeed}");

        Check("a camera nobody has re-tuned resolves to the built-in power",
            off.PtzPowerFor(cam) == RecordingDefaults.PtzPower);

        Check("and one that has been re-tuned resolves to what it was given",
            new OpenTrueViewConfig
            {
                Cameras = { cam with { Tuning = new RecordingOverrides { PtzPower = 2 } } }
            }.PtzPowerFor(cam with { Tuning = new RecordingOverrides { PtzPower = 2 } }) == 2);

        // Reads clamp and writes refuse, and the split is deliberate: a config holding 40 has to
        // keep loading, and a person typing 40 has misunderstood the scale.
        Check("a stored power outside the scale is clamped rather than refusing to load",
            new OpenTrueViewConfig
            {
                Cameras = { cam with { Tuning = new RecordingOverrides { PtzPower = 40 } } }
            }.PtzPowerFor(cam with { Tuning = new RecordingOverrides { PtzPower = 40 } }) == PtzPower.Highest &&
            new OpenTrueViewConfig
            {
                Cameras = { cam with { Tuning = new RecordingOverrides { PtzPower = -3 } } }
            }.PtzPowerFor(cam with { Tuning = new RecordingOverrides { PtzPower = -3 } }) == PtzPower.Lowest);

        Check("power runs 1 to 10 and maps onto the whole velocity range",
            PtzPower.SpeedOf(PtzPower.Lowest) == 0.1 && PtzPower.SpeedOf(PtzPower.Highest) == 1.0);

        // ---- the measured deadband, which is the whole content of PtzPower ---------------
        //
        // A Reolink pan does not respond below about half speed - six consecutive nudges at 0.05
        // moved cam-32 not at all, flat to three decimals, and 0.15 and 0.25 were the same, while
        // the same camera's tilt moved happily at 0.05. So a straight power-to-speed map would make
        // powers 1 to 4 silently do nothing for left and right on every camera on this fleet that
        // has a motor: accepted, reported as applied, and changing nothing anybody could see.
        //
        // Broken on purpose to prove these hold: making FloorFor return 0 unconditionally fails
        // exactly the next two checks and nothing else - the tilt, ONVIF and verbatim checks below
        // are the ones asserting that the compensation stays OFF where it was never measured, so
        // they pass either way and the pair above is the whole of what the floor buys.
        var hold = TimeSpan.FromSeconds(0.4);

        var gentlePan = PtzPower.Resolve(1, PtzVia.Reolink, PtzDirection.Left, hold);

        Check("a Reolink pan below the measured floor goes out AT the floor, not below it",
            gentlePan.Speed == PtzPower.ReolinkPanFloor && gentlePan.Adjusted,
            gentlePan.Describe);

        Check("and it is held for less, so a low power is a smaller move rather than an ignored one",
            gentlePan.Hold < hold && gentlePan.Hold >= PtzPower.ShortestNudge,
            $"{gentlePan.Hold.TotalSeconds:0.###}s of {hold.TotalSeconds:0.###}s");

        // Tilt was measured moving at 0.05 on that same camera in that same session, so applying
        // pan's floor to it would be this code inventing a limit rather than reporting one.
        var gentleTilt = PtzPower.Resolve(1, PtzVia.Reolink, PtzDirection.Up, hold);

        Check("tilt has no such floor, because tilt was measured moving at 0.05",
            gentleTilt.Speed == 0.1 && gentleTilt.Hold == hold && !gentleTilt.Adjusted,
            gentleTilt.Describe);

        // Keyed on the transport, never on a model string - PtzVia.Reolink is itself decided by
        // asking the camera, so a firmware update that gives these a real ONVIF PTZ service moves
        // them out of this case without anybody editing a list.
        Check("ONVIF is not compensated, because the floor was measured on the vendor API",
            !PtzPower.Resolve(1, PtzVia.Onvif, PtzDirection.Left, hold).Adjusted);

        Check("a power at or above the floor is left entirely alone",
            PtzPower.Resolve(5, PtzVia.Reolink, PtzDirection.Left, hold) is
                { Speed: 0.5, Adjusted: false } settled && settled.Hold == hold);

        // A hold may only ever come down here. Somebody asking for a gentle move must not be handed
        // a longer one because the arithmetic went the wrong way on an already-short nudge.
        Check("compensating never lengthens a nudge, however short the caller's hold",
            PtzPower.Resolve(1, PtzVia.Reolink, PtzDirection.Left, TimeSpan.FromMilliseconds(50))
                .Hold <= TimeSpan.FromMilliseconds(50));

        // The escape hatch stays an escape hatch. --speed is the instrument that FOUND the
        // deadband, and a version of it that quietly corrected itself would have hidden it.
        Check("a raw speed is sent verbatim, deadband and all",
            PtzPower.Verbatim(0.05, hold) is { Speed: 0.05, Adjusted: false } raw && raw.Hold == hold);

        // ---- the stub heuristic, both ways ----------------------------------------------
        //
        // It must fire on the shape cam-17 answers with, and it must NOT fire on a camera that
        // reports a real position - cam-23 sits at zoom 0.065 with MoveStatus IDLE, and a
        // heuristic that condemned that would be refusing to believe a lens that plainly works.
        var stub = new CameraPtzReport("cam-17", "OFFICE 1", "x")
        {
            Via = PtzVia.Onvif,
            Nodes = [new PtzNodeFacts("ptz0", "ptz0") { ContinuousPanTilt = pt }],
            Status = new PtzStatus(0, 0, 0) { At = DateTimeOffset.UnixEpoch }
        };

        Check("a node reporting the origin, no move status and an epoch clock reads as a stub",
            stub.LooksLikeAStub);

        var real = stub with
        {
            Status = new PtzStatus(0, 0, 0.065) { PanTiltState = null, ZoomState = "IDLE" }
        };

        Check("but a camera reporting a real position and a move status does not",
            !real.LooksLikeAStub);

        // ---- and it is only ever asked of ONVIF ------------------------------------------

        Check("a camera answering on its own API is never called a stub",
            !(stub with { Via = PtzVia.Reolink }).LooksLikeAStub);

        // ---- the session leak, pinned as a tripwire --------------------------------------
        //
        // A behaviour rather than a value, and it cannot be tested without a camera - so what is
        // pinned is the SHAPE that makes it possible. Driving this for real exhausted a live
        // RLC-423's login slots in an afternoon: every command was its own process, every one
        // logged in, none logged out, and the camera then refused every further login with
        // rspCode -5 while still recording perfectly over RTSP. Recording never stopped, which is
        // exactly why nothing looked wrong.
        Check("the Reolink client can be disposed, which is how its session gets handed back",
            typeof(IAsyncDisposable).IsAssignableFrom(typeof(ReolinkPtz)));

        // And that a refused login is its own type, so a survey can tell "I could not ask" from
        // "this camera does not move". Rounding the first down to the second reported four PTZ
        // domes as fixed - the reassuring direction, on the one question this feature exists for.
        Check("a refused login is distinguishable from a camera with nothing to move",
            typeof(ReolinkLoginException).IsSubclassOf(typeof(Exception)) &&
            !typeof(ReolinkLoginException).IsAssignableFrom(typeof(InvalidOperationException)));
    }

    /// <summary>
    /// A lock this account cannot open is not a lock that is busy, and saying so cost a live site
    /// an afternoon.
    ///
    /// <para>The config lock had one predicate for both failures - <c>ex is IOException or
    /// UnauthorizedAccessException</c> - with a comment asserting they "mean the same thing here".
    /// They do not. A sharing violation is an IOException and clears by itself; an
    /// UnauthorizedAccessException is the ACL refusing and never clears. On this site a service
    /// running as SYSTEM created the lock file first, under a ProgramData ACL granting Users only
    /// ReadAndExecute, and every <c>config set</c> from an ordinary console then waited ten
    /// seconds and reported the file as being written by something else. Nothing was writing it.
    /// The message sent somebody hunting a process that did not exist.</para>
    ///
    /// <para>Driven with a real denied ACL rather than a mocked exception, because the thing worth
    /// pinning is which exception Windows actually raises - that is the whole of what went wrong,
    /// and a fixture that threw the exception the test expected would have agreed with the
    /// original bug.</para>
    /// </summary>
    private static void ALockThatIsForbiddenIsNotALockThatIsBusy()
    {
        if (!OperatingSystem.IsWindows())
        {
            Check("a forbidden lock is told apart from a busy one (Windows only)", true,
                "skipped off Windows - the ACL is the whole mechanism");
            return;
        }

        var dir = Path.Combine(Path.GetTempPath(), $"otv-lockacl-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);

        var configPath = Path.Combine(dir, "opentrueview.json");
        var lockPath = ConfigWriter.LockPathFor(configPath);

        System.Security.Principal.NTAccount? me = null;
        System.Security.AccessControl.FileSystemAccessRule? deny = null;

        try
        {
            new OpenTrueViewConfig
            {
                Storage = new StorageOptions { Root = Path.Combine(dir, "footage") },
                Cameras = { new CameraConfig { Id = "cam-1", Host = "192.168.20.1", Username = "x",
                                               Password = Secret.Plain("") } }
            }.Save(configPath);

            // The lock file, then an explicit Deny on writing it - which is what a file created by
            // another account under ProgramData amounts to for this one.
            File.WriteAllBytes(lockPath, []);

            me = new System.Security.Principal.NTAccount(
                System.Security.Principal.WindowsIdentity.GetCurrent().Name);

            var acl = new FileInfo(lockPath).GetAccessControl();

            deny = new System.Security.AccessControl.FileSystemAccessRule(
                me,
                System.Security.AccessControl.FileSystemRights.Write |
                System.Security.AccessControl.FileSystemRights.ReadData,
                System.Security.AccessControl.AccessControlType.Deny);

            acl.AddAccessRule(deny);
            new FileInfo(lockPath).SetAccessControl(acl);

            // Confirm the denial is real before asserting anything about it. A check that passed
            // because the ACL never took would be testing nothing at all.
            var denied = false;
            try
            {
                using var probe = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite,
                    FileShare.None);
            }
            catch (UnauthorizedAccessException) { denied = true; }

            Check("the fixture really is denied, so the check below means something", denied);

            if (!denied) return;

            Exception? thrown = null;
            try
            {
                ConfigWriter.Update<bool>(c => (c, true), path: configPath);
            }
            catch (Exception ex) { thrown = ex; }

            Check("a lock the ACL forbids is reported as forbidden, not as busy",
                thrown is ConfigLockDeniedException,
                thrown?.GetType().Name ?? "nothing was thrown");

            Check("and it names the lock file and the remedy rather than a phantom process",
                thrown?.Message.Contains("not allowed to open") == true &&
                thrown.Message.Contains("waiting will not help"),
                thrown?.Message);
        }
        finally
        {
            try
            {
                if (me is not null && deny is not null && File.Exists(lockPath))
                {
                    var acl = new FileInfo(lockPath).GetAccessControl();
                    acl.RemoveAccessRule(deny);
                    new FileInfo(lockPath).SetAccessControl(acl);
                }
            }
            catch { }

            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    // ------------------------------------------------------------------------- finding cameras
    // Each parser is fed the answer one of this site's own cameras gave on 2026-12-18.

    private static void ACameraPagePortOnlyExistsBesideASiteItsSessionReaches()
    {
        // This site's own arrangement: loopback http, Tailscale https, the phone's API port.
        string[] site = ["http://127.0.0.1:5087", "https://100.110.195.64:5443"];
        string[] api = ["https://0.0.0.0:5444"];

        Check("camera pages: http beside the loopback site and https beside the Tailscale one start",
            CameraPage.Refusals(site, api, ["http://127.0.0.1:5088", "https://100.110.195.64:5445"]).Count == 0);

        // The session cookie is SameSite=Strict, and http and https are different sites, so a
        // camera port on the other scheme would 401 everybody for ever. Refused, not discovered.
        Check("camera pages: a port on a scheme no site binding shares is refused",
            CameraPage.Refusals(site, api, ["https://127.0.0.1:5088"]).Count == 1);

        Check("camera pages: a port on an address no site binding shares is refused",
            CameraPage.Refusals(site, api, ["https://192.168.20.19:5445"]).Count == 1);

        Check("camera pages: a wildcard site pairs with a camera port on any address of its scheme",
            CameraPage.Refusals(["https://0.0.0.0:5443"], [], ["https://100.110.195.64:5445"]).Count == 0
            && CameraPage.Refusals(["https://+:5443"], [], ["https://0.0.0.0:5445"]).Count == 0);

        Check("camera pages: a port shared with the site or the API binding is refused",
            CameraPage.Refusals(site, api, ["https://100.110.195.64:5443"]).Any(r => r.Contains("5443"))
            && CameraPage.Refusals(["https://0.0.0.0:5443"], api, ["https://0.0.0.0:5444"]).Any(r => r.Contains("5444")));

        Check("camera pages: a binding whose port cannot be read is refused",
            CameraPage.Refusals(site, api, ["http://+"]).Any(r => r.Contains("cannot be read")));

        // The browser is sent to the host exactly as it typed it, or its cookie stays behind.
        Check("camera pages: the address handed back is the one this browser reached the site on",
            CameraPage.UrlFor(["http://127.0.0.1:5088", "https://0.0.0.0:5445"], "https", "100.110.195.64:5443")
                == "https://100.110.195.64:5445/__otv/opened"
            && CameraPage.UrlFor(["http://127.0.0.1:5088"], "http", "127.0.0.1:5087") == "http://127.0.0.1:5088/__otv/opened"
            && CameraPage.UrlFor(["https://[::]:5445"], "https", "[fd7a::1]:5443") == "https://[fd7a::1]:5445/__otv/opened");

        Check("camera pages: no port for this address is null, and the page says so in words",
            CameraPage.UrlFor(["http://127.0.0.1:5088"], "https", "100.110.195.64:5443") is null
            && CameraPage.UrlFor([], "http", "127.0.0.1:5087") is null);
        // Through a router forward the browser types a name and arrives on the local address.
        Check("camera pages: a visitor by name, arriving on the address a camera binding uses, is sent there under the name",
            CameraPage.UrlFor(["http://127.0.0.1:5088", "https://100.110.195.64:5445", "https://192.168.20.19:5445"], "https", "mpms.aptcams.com:5443", "192.168.20.19")
                == "https://mpms.aptcams.com:5445/__otv/opened"
            && CameraPage.UrlFor(["https://192.168.20.19:5445"], "https", "mpms.aptcams.com:5443", "::ffff:192.168.20.19")
                == "https://mpms.aptcams.com:5445/__otv/opened");
        Check("camera pages: arriving on an address with no camera binding still finds none",
            CameraPage.UrlFor(["http://127.0.0.1:5088", "https://100.110.195.64:5445"], "https", "mpms.aptcams.com:5443", "192.168.20.19") is null);

        Check("camera pages: --camera-urls is carried into the boot entry, and refused there too",
            Autostart.WebArguments(["http://127.0.0.1:5087"], [], new Users(), ["http://127.0.0.1:5088"])
                is { Refusals.Count: 0 } ok && ok.Arguments.Contains("--camera-urls \"http://127.0.0.1:5088\"")
            && Autostart.WebArguments([], [], new Users(), ["https://127.0.0.1:5088"]).Refusals.Count > 0);
    }

    private static void ACameraNeverSeesOpenTrueViewsOwnCookies()
    {
        var forwarded = CameraPage.ForwardCookies(
            "opentrueview=CfDJ8secret; WebSession_d1104bace9=abc; otv-campage=TOKEN; language=en");
        Check("camera pages: the session and the grant are stripped, the camera's own cookies kept",
            forwarded == "WebSession_d1104bace9=abc; language=en", forwarded);

        // Dahua and Hikvision set cookies from JavaScript, not only Set-Cookie - a filter built
        // from Set-Cookie alone would strip the camera's own session and sign-in would fail.
        Check("camera pages: a cookie the camera page set for itself is passed on",
            CameraPage.ForwardCookies("DhWebClientSessionID=123") == "DhWebClientSessionID=123");

        Check("camera pages: nothing left to forward is no Cookie header at all",
            CameraPage.ForwardCookies("opentrueview=x; otv-campage=y") is null
            && CameraPage.ForwardCookies(null) is null);

        Check("camera pages: a camera may not set a cookie under OpenTrueView's own names",
            CameraPage.AcceptSetCookie("opentrueview=evil; path=/") is null
            && CameraPage.AcceptSetCookie("OTV-CAMPAGE=x") is null);

        // A Domain naming the camera's own address makes the browser reject the cookie on any
        // other host - a camera that will not stay signed in.
        var kept = CameraPage.AcceptSetCookie("WebSession_d1=abc; Domain=192.168.20.22; path=/; HttpOnly");
        Check("camera pages: a camera's Domain attribute is removed and the rest kept",
            kept == "WebSession_d1=abc; path=/; HttpOnly", kept);

        Check("camera pages: the names a camera's page used are what gets cleared next time",
            CameraPage.Names("a=1; opentrueview=2; b=3").SequenceEqual(["a", "b"])
            && CameraPage.SetCookieName("WebClientSessionID=9; path=/") == "WebClientSessionID");
    }

    private static void ACameraPageIsKeptToItsOwnOrigin()
    {
        const string ours = "https://100.110.195.64:5445", cam = "http://192.168.20.22";

        Check("camera pages: Origin and Referer reach the camera as its own address",
            CameraPage.ToCamera("https://100.110.195.64:5445/doc/page/login.asp", ours, cam)
                == "http://192.168.20.22/doc/page/login.asp");

        Check("camera pages: a redirect to the camera's own address comes back through this port",
            CameraPage.FromCamera("http://192.168.20.22/doc/page/login.asp", ours, cam)
                == "https://100.110.195.64:5445/doc/page/login.asp"
            && CameraPage.FromCamera("/relative", ours, cam) == "/relative");

        Check("camera pages: a redirect anywhere else is the camera's decision and left alone",
            CameraPage.FromCamera("https://mydownload.store/x", ours, cam) == "https://mydownload.store/x");

        // HSTS from a camera would pin itself on the site's own address - on a self-signed host
        // that removes the browser's click-through and locks the administrator out of everything.
        Check("camera pages: a camera's HSTS never reaches the browser",
            CameraPage.DropFromCamera("Strict-Transport-Security") && !CameraPage.DropFromCamera("Content-Type"));

        // Every camera is served at one address. A Reolink's Last-Modified with no Cache-Control
        // was guessed fresh for hours, and every camera opened after it showed the Reolink.
        Check("camera pages: a camera's caching headers never reach the browser, nor the browser's to a camera",
            new[] { "Last-Modified", "ETag", "Cache-Control", "Expires" }.All(CameraPage.DropFromCamera)
            && CameraPage.DropToCamera("If-Modified-Since") && CameraPage.DropToCamera("If-None-Match"));

        Check("camera pages: the browser's cookie and connection headers are not passed as-is",
            CameraPage.DropToCamera("Cookie") && CameraPage.DropToCamera("Host")
            && CameraPage.DropToCamera("X-Forwarded-For") && !CameraPage.DropToCamera("Authorization"));

        // A camera page is the same site as OpenTrueView, so it could send requests carrying the
        // administrator's session. Anything whose Origin is a camera port is refused by the site.
        Check("camera pages: a request to the site from a camera page's origin is recognised",
            CameraPage.FromCameraPort("https://100.110.195.64:5445", new HashSet<int> { 5445 })
            && !CameraPage.FromCameraPort("https://100.110.195.64:5443", new HashSet<int> { 5445 })
            && !CameraPage.FromCameraPort(null, new HashSet<int> { 5445 }));
    }

    private static void TheCodesAreTheStandardsCodes()
    {
        // RFC 6238 appendix B, SHA-1, cut to the six digits every authenticator app shows.
        var rfc = SecondStep.Base32(System.Text.Encoding.ASCII.GetBytes("12345678901234567890"));
        Check("authenticator: the secret is the RFC's own, in base32", rfc == "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", rfc);

        string At(long unix) => SecondStep.CodeAt(rfc, SecondStep.StepAt(DateTimeOffset.FromUnixTimeSeconds(unix)));
        Check("authenticator: RFC 6238's test vectors, to the digit",
            At(59) == "287082" && At(1111111109) == "081804" && At(1234567890) == "005924"
            && At(2000000000) == "279037", $"{At(59)} {At(1111111109)} {At(1234567890)} {At(2000000000)}");

        var secret = SecondStep.NewSecret();
        Check("authenticator: a new secret is 160 bits and reads back",
            secret.Length == 32 && SecondStep.FromBase32(secret).Length == 20);

        var uri = SecondStep.OtpauthUri(secret, "admin", "MPMS-CAM");
        Check("authenticator: the QR carries the secret, the site and the account an app shows",
            uri.StartsWith("otpauth://totp/Open%20True%20View:MPMS-CAM%3Aadmin?") && uri.Contains($"secret={secret}")
            && uri.Contains("digits=6") && uri.Contains("period=30"), uri);
    }

    private static void ACodeWorksOnceAndRecoveryCodesOnceEach()
    {
        var secret = SecondStep.NewSecret();
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_015);
        var step = SecondStep.StepAt(now);
        var code = SecondStep.CodeAt(secret, step);

        Check("authenticator: the code for now is accepted, typed with a space or not",
            SecondStep.Verify(secret, code, now, null) == step
            && SecondStep.Verify(secret, code[..3] + " " + code[3..], now, null) == step);

        Check("authenticator: a phone thirty seconds out either way still signs in",
            SecondStep.Verify(secret, SecondStep.CodeAt(secret, step - 1), now, null) == step - 1
            && SecondStep.Verify(secret, SecondStep.CodeAt(secret, step + 1), now, null) == step + 1);

        Check("authenticator: a code two steps old is refused",
            SecondStep.Verify(secret, SecondStep.CodeAt(secret, step - 2), now, null) is null);

        // Read over a shoulder or lifted off the wire, a code is good for thirty seconds - and
        // must not be good twice.
        Check("authenticator: a step already used is refused, so no code works twice",
            SecondStep.Verify(secret, code, now, lastUsed: step) is null
            && SecondStep.Verify(secret, SecondStep.CodeAt(secret, step - 1), now, lastUsed: step) is null);

        Check("authenticator: not six digits is not a code",
            SecondStep.Verify(secret, "12345", now, null) is null && SecondStep.Verify(secret, null, now, null) is null);

        var recovery = SecondStep.NewRecoveryCodes();
        var users = new Users().With(Users.Create("ann", "a long enough password", UserRole.Admin) with
        {
            Authenticator = new Authenticator
            {
                Secret = Secret.Plain(secret),
                Recovery = recovery.Select(SecondStep.HashRecovery).ToList()
            }
        });

        Check("authenticator: ten recovery codes, distinct, in an alphabet that copies off paper",
            recovery.Count == 10 && recovery.Distinct().Count() == 10
            && recovery.All(r => r.Length == 11 && !r.Any(c => "01OIL".Contains(c))));

        var first = users.CheckCode("ann", recovery[3].ToLowerInvariant(), now, out var spent, out var left);
        var again = spent.CheckCode("ann", recovery[3], now, out _, out _);
        Check("authenticator: a recovery code signs in once, in any case, and is then spent",
            first && left == 9 && !again && spent.Find("ann")!.Authenticator!.Recovery.Count == 9);

        var app = users.CheckCode("ann", code, now, out var used, out var noRecovery);
        Check("authenticator: an app code is recorded as used, and the store saves that",
            app && noRecovery is null && used.Find("ann")!.Authenticator!.LastStep == step
            && !used.CheckCode("ann", code, now, out _, out _));

        Check("authenticator: an account with none accepts no code at all",
            !new Users().With(Users.Create("bob", "a long enough password", UserRole.Viewer))
                .CheckCode("bob", code, now, out _, out _));

        // Written and read back through the real store, because the level is an enum in a file
        // whose own serializer decides how enums are spelled.
        var path = Path.Combine(Path.GetTempPath(), $"otv-2fa-{Guid.NewGuid():N}.json");
        try
        {
            users.WithSignInPolicy(new SecondStepPolicy { Level = SecondStepLevel.Admins, ExemptThisMachine = true }).Save(path);
            var text = File.ReadAllText(path);
            var back = Users.Load(path);
            Check("authenticator: the policy and the authenticator survive the account store",
                text.Contains("\"level\": \"admins\"") && back.SignInPolicy is { Level: SecondStepLevel.Admins, ExemptThisMachine: true }
                && back.Find("ann")!.Authenticator!.Recovery.Count == 10, text.Length.ToString());

            File.WriteAllText(path, "{ \"accounts\": [] }");
            Check("authenticator: a store from before this existed reads as optional, changing nothing",
                Users.Load(path).SignInPolicy is { Level: SecondStepLevel.Optional, ExemptThisMachine: false });
        }
        finally
        {
            File.Delete(path);
        }

        Check("authenticator: the code step is a cookie endpoint, shut on the API-only binding",
            !ApiBinding.Allows("/api/session/signin/code", bearerAuthenticated: true));
    }

    private static void EachSiteChoosesWhoMustGiveACode()
    {
        var admin = Users.Create("ann", "a long enough password", UserRole.Admin);
        var viewer = Users.Create("bob", "a long enough password", UserRole.Viewer);
        var enrolled = viewer with { Authenticator = new Authenticator { Secret = Secret.Plain("X") } };

        SecondStepPolicy P(SecondStepLevel l, bool exempt = false) => new() { Level = l, ExemptThisMachine = exempt };

        Check("authenticator: optional, the default, asks nobody who has not added one",
            !SecondStep.Required(P(SecondStepLevel.Optional), admin, false)
            && !SecondStep.Required(P(SecondStepLevel.Optional), viewer, false));

        // Turning it on for yourself and then not being asked would be a promise broken quietly.
        Check("authenticator: anybody who added one is asked, whatever the site's level - even off",
            SecondStep.Required(P(SecondStepLevel.Optional), enrolled, false)
            && SecondStep.Required(P(SecondStepLevel.Off), enrolled, false));

        Check("authenticator: 'admins' asks administrators and not viewers",
            SecondStep.Required(P(SecondStepLevel.Admins), admin, false)
            && !SecondStep.Required(P(SecondStepLevel.Admins), viewer, false));

        Check("authenticator: 'everyone' asks every account",
            SecondStep.Required(P(SecondStepLevel.Everyone), viewer, false)
            && SecondStep.Required(P(SecondStepLevel.Everyone), admin, false));

        Check("authenticator: this machine is exempt only when the site chose that",
            !SecondStep.Required(P(SecondStepLevel.Everyone, exempt: true), admin, atThisMachine: true)
            && SecondStep.Required(P(SecondStepLevel.Everyone, exempt: true), admin, atThisMachine: false)
            && SecondStep.Required(P(SecondStepLevel.Everyone), admin, atThisMachine: true));
    }

    private static X509Certificate2 TestCertificate(string[] names, DateTimeOffset notAfter)
    {
        using var key = System.Security.Cryptography.RSA.Create(2048);
        var request = new CertificateRequest($"CN={names[0]}", key,
            System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        foreach (var n in names) san.AddDnsName(n);
        request.CertificateExtensions.Add(san.Build());
        return request.CreateSelfSigned(notAfter.AddDays(-30), notAfter);
    }

    private static void ThePhonePortKeepsTheCertificateItPinned()
    {
        var now = DateTimeOffset.UtcNow;
        var self = TestCertificate(["localhost"], now.AddDays(700));
        var named = TestCertificate(["mpms.aptcams.com"], now.AddDays(80));

        Check("certificate: a browser asking for the site's name gets the named certificate",
            NamedCertificate.Pick(self, named, "mpms.aptcams.com", phonePort: false, now) == named);

        // The phone app pins the self-signed fingerprint. A real certificate must never cost a re-pair.
        Check("certificate: the phone's port gets the pinned self-signed one, even for the name",
            NamedCertificate.Pick(self, named, "mpms.aptcams.com", phonePort: true, now) == self);

        Check("certificate: an IP address, another name or no name gets the self-signed one",
            NamedCertificate.Pick(self, named, "100.110.195.64", false, now) == self
            && NamedCertificate.Pick(self, named, "other.example.com", false, now) == self
            && NamedCertificate.Pick(self, named, null, false, now) == self);

        Check("certificate: a named certificate that has run out is not served",
            NamedCertificate.Pick(self, named, "mpms.aptcams.com", false, now.AddDays(81)) == self);

        var wildcard = TestCertificate(["*.example.com"], now.AddDays(80));
        Check("certificate: a wildcard covers one label and no more",
            NamedCertificate.Covers(wildcard, "cameras.example.com") && !NamedCertificate.Covers(wildcard, "a.b.example.com")
            && !NamedCertificate.Covers(wildcard, "example.com") && NamedCertificate.Covers(named, "MPMS.aptcams.com."));

        var le = new CertificateChoice { Source = CertificateSource.LetsEncrypt, Expires = now.AddDays(60) };
        Check("certificate: renewal is due inside 30 days, or when there never was one",
            !NamedCertificate.Due(le, now) && NamedCertificate.Due(le with { Expires = now.AddDays(29) }, now)
            && NamedCertificate.Due(le with { Expires = null }, now)
            && !NamedCertificate.Due(new CertificateChoice(), now));

        Check("certificate: a name, not an address, is what a certificate can be for",
            NamedCertificate.LooksLikeAName("mpms.aptcams.com") && !NamedCertificate.LooksLikeAName("100.110.195.64")
            && !NamedCertificate.LooksLikeAName("localhost") && !NamedCertificate.LooksLikeAName("bad_name.example.com"));

        var refused = new List<string>();
        // A real .pfx with no private key in it - the shape somebody exports by mistake.
        var keyless = X509CertificateLoader.LoadCertificate(self.Export(X509ContentType.Cert)).Export(X509ContentType.Pkcs12);
        try { NamedCertificate.Import(keyless, null, new CertificateChoice(), _ => { }); }
        catch (InvalidOperationException ex) { refused.Add(ex.Message); }
        Check("certificate: an uploaded certificate without its key is refused before it is served",
            refused.Count == 1 && refused[0].Contains("no private key"), refused.FirstOrDefault());
    }

    private static void LetsEncryptsAnswersAreWorkedOutTheStandardWay()
    {
        // A key authorisation's digest, worked out independently (Python hashlib) and pinned.
        Check("certificate: the TXT value is base64url SHA-256 of the key authorisation",
            Acme.DnsValue("evaGxfADs6pSRb2LAv9IZf17Dt3juxGJ-PCt92wr-oA.9jg46WB3rR_AHD-EBXdN7cBkH1WOu0tA3M9fm21mqTI")
                == "lCM7cZyQXcVHK2nnW3jjAhNT3Fvm18UN-kWZZknKoYM");

        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var jwk = Acme.Jwk(key);
        Check("certificate: the account key's JWK has its members in RFC 7638's order, nothing else",
            jwk.StartsWith("{\"crv\":\"P-256\",\"kty\":\"EC\",\"x\":\"") && jwk.Contains("\",\"y\":\"")
            && !jwk.Contains('=') && Acme.Thumbprint(key).Length == 43, jwk);

        Check("certificate: the key authorisation is token, dot, thumbprint",
            Acme.KeyAuthorization("tok", key) == $"tok.{Acme.Thumbprint(key)}");

        Check("certificate: Dynu's challenge node sits under the name's own node",
            DynuDns.ChallengeNode("mpms") == "_acme-challenge.mpms" && DynuDns.ChallengeNode("") == "_acme-challenge");

        // What Dynu was sent when it answered 501 on the first real run, and what it is sent now.
        var rec = DynuDns.TxtRecord("aptcams.com", "_acme-challenge.mpms", "v");
        Check("certificate: the TXT record carries what a client known to work sends - TTL 300 and both names",
            rec["ttl"]!.GetValue<int>() == 300 && rec["recordType"]!.GetValue<string>() == "TXT"
            && rec["hostname"]!.GetValue<string>() == "_acme-challenge.mpms.aptcams.com"
            && rec["domainName"]!.GetValue<string>() == "aptcams.com" && rec["textData"]!.GetValue<string>() == "v",
            rec.ToJsonString());

        // Dynu's nameservers are not in step (ns1-ns2 11.5s behind ns3-ns6, measured), so the wait
        // asks the closest zone's servers and needs every one of them.
        var zones = DnsTxt.Zones("_acme-challenge.mpms.aptcams.com");
        Check("certificate: the record's zone is looked for closest first, and never as a bare TLD",
            zones.SequenceEqual(["mpms.aptcams.com", "aptcams.com"]) && DnsTxt.Zones("_acme-challenge.example.com").SequenceEqual(["example.com"]),
            string.Join(",", zones));
        string[] six = ["ns1", "ns2", "ns3", "ns4", "ns5", "ns6"];
        Check("certificate: four of six nameservers answering is not visible - the two slow ones are still owed",
            DnsTxt.Missing(six, new HashSet<string> { "ns3", "ns4", "ns5", "ns6" }).SequenceEqual(["ns1", "ns2"])
            && DnsTxt.Missing(six, new HashSet<string>(six)).Count == 0);
        Check("certificate: after every nameserver answers there is still a margin before Let's Encrypt is asked",
            DnsTxt.Margin >= TimeSpan.FromSeconds(10));

        // The Remote access tab reads the firewall instead of printing a command under every port.
        // This site's own rules, as they stood on 2026-12-21.
        const int pub = 4, priv = 2;
        FirewallRule[] rules =
        [
            new("OpenTrueView site 5443 (Tailscale)", true, true, true, FirewallRules.Tcp, "5443", "*", "100.64.0.0/255.192.0.0", FirewallRules.AllProfiles),
            new("OpenTrueView site 5443 (router forward)", true, true, true, FirewallRules.Tcp, "5443", "192.168.20.19", "*", FirewallRules.AllProfiles),
            new("OpenTrueView camera pages 5445 (Tailscale)", true, true, true, FirewallRules.Tcp, "5445", "*", "100.64.0.0/255.192.0.0", FirewallRules.AllProfiles),
            new("old and switched off", false, true, true, FirewallRules.Tcp, "5446", "*", "*", FirewallRules.AllProfiles),
            new("only on a domain network", true, true, true, FirewallRules.Tcp, "5447", "*", "*", 1),
            new("a range", true, true, true, FirewallRules.Tcp, "5000-5500", "192.168.20.0/24", "*", FirewallRules.AllProfiles),
        ];
        var lanSite = FirewallRules.Judge(rules, 5443, "192.168.20.19", pub | priv);
        var tsCams = FirewallRules.Judge(rules, 5445, "100.110.195.64", pub | priv);
        var lanCams = FirewallRules.Judge(rules.Where(r => !r.Name.StartsWith("a range")), 5445, "192.168.20.19", pub | priv);
        Check("remote access: the site on the local address is let in from anywhere, as a forward needs",
            lanSite is { Open: true, FromAnywhere: true } && lanSite.Rules.Contains("OpenTrueView site 5443 (router forward)"), string.Join(",", lanSite.Rules));
        Check("remote access: a Tailscale-only rule is open, and says it is not from anywhere",
            tsCams is { Open: true, FromAnywhere: false } && tsCams.From == "100.64.0.0/255.192.0.0", tsCams.From);
        Check("remote access: camera pages on the local address are let in only from Tailscale - a forward would not get through, so the button is offered",
            lanCams is { Open: true, FromAnywhere: false } && lanCams.From == "100.64.0.0/255.192.0.0", lanCams.From);
        Check("remote access: a port no rule mentions is not let in at all",
            FirewallRules.Judge(rules, 6000, "192.168.20.19", pub | priv) is { Open: false, BlockedBy: null });
        Check("remote access: a disabled rule, or one for a profile not in force, lets nothing in",
            !FirewallRules.Judge(rules, 5446, "10.0.0.9", pub).Open && !FirewallRules.Judge(rules, 5447, "10.0.0.9", pub | priv).Open);
        Check("remote access: port ranges and subnets in a rule are honoured",
            FirewallRules.Judge(rules, 5300, "192.168.20.19", pub).Open && !FirewallRules.Judge(rules, 5300, "192.168.30.5", pub).Open);
        Check("remote access: a block rule wins over an allow, as it does in Windows Firewall",
            FirewallRules.Judge(rules.Append(new("deny it", true, true, false, FirewallRules.Tcp, "5443", "*", "*", FirewallRules.AllProfiles)), 5443, "192.168.20.19", pub)
                is { Open: false, BlockedBy: "deny it" });
        Check("remote access: with the firewall off for every profile, nothing needs allowing",
            FirewallRules.Judge([], 5443, "192.168.20.19", pub, firewallOn: false) is { Open: true, FromAnywhere: true });
        FirewallRule[] others =
        [
            new("AnyDesk", true, true, true, FirewallRules.Tcp, "*", "*", "*", FirewallRules.AllProfiles, Program: @"C:\Program Files (x86)\AnyDesk\AnyDesk.exe"),
            new("Some service", true, true, true, 256, "*", "*", "*", FirewallRules.AllProfiles, Service: "SomeSvc"),
            new("A Store app", true, true, true, 256, "*", "*", "*", FirewallRules.AllProfiles, Package: "S-1-15-2-1"),
            new("Microsoft Store", true, true, true, 256, "", "*", "*", 7, Owner: "S-1-5-21-1810292657-1622978294-615905392-1001"),
            new("ours", true, true, true, FirewallRules.Tcp, "*", "*", "*", FirewallRules.AllProfiles, Program: @"C:\Program Files\OpenTrueView\OpenTrueView.Web.exe"),
        ];
        Check("remote access: rules for another program, a service or a Store app do not let this one in",
            !FirewallRules.Judge(others.Take(4), 5443, "192.168.20.19", pub, program: @"C:\Program Files\OpenTrueView\OpenTrueView.Web.exe").Open);
        Check("remote access: a rule for this very program does",
            FirewallRules.Judge(others, 5443, "192.168.20.19", pub, program: @"c:\program files\opentrueview\OPENTRUEVIEW.WEB.EXE").Rules.SequenceEqual(["ours"]));
        Check("remote access: a wildcard binding counts only rules for every local address",
            !FirewallRules.Judge(rules, 5443, "0.0.0.0", pub).FromAnywhere && FirewallRules.Judge(rules, 5443, "0.0.0.0", pub).Open);

        // Which address the listen button adds - and that it adds nothing already there.
        Check("remote access: the site gets the local address on the port it already uses over HTTPS",
            WebSelfChange.AddressToAdd(["http://127.0.0.1:5087", "https://100.110.195.64:5443"], "192.168.20.19", 5443) == "https://192.168.20.19:5443");
        Check("remote access: nothing is added when it already listens there, or on every address",
            WebSelfChange.AddressToAdd(["http://127.0.0.1:5087", "https://192.168.20.19:5443"], "192.168.20.19", 5443) is null
            && WebSelfChange.AddressToAdd(["https://0.0.0.0:5443"], "192.168.20.19", 5443) is null);
        Check("remote access: a loopback-only site gets HTTPS on the usual port, never plain HTTP off loopback",
            WebSelfChange.AddressToAdd(["http://127.0.0.1:5087"], "192.168.20.19", 5443) == "https://192.168.20.19:5443");
        var script = WebSelfChange.RestartScript("OpenTrueView web");
        Check("remote access: the restart helper ends and starts the web task, then removes itself, with no console-only command",
            script.Contains("/end /tn \"OpenTrueView web\"") && script.Contains("/run /tn \"OpenTrueView web\"")
            && script.Contains($"/delete /tn \"{WebSelfChange.RestartTask}\"") && !script.Contains("timeout "));

        // Dynu refuses a chunked body as "Invalid." - measured - so the length must be known before sending.
        using (var content = DynuDns.Body(rec))
            Check("certificate: what is sent to Dynu has its length known up front, so it is never sent chunked",
                content.Headers.ContentLength == System.Text.Encoding.UTF8.GetByteCount(rec.ToJsonString())
                && content.Headers.ContentType?.MediaType == "application/json",
                $"length {content.Headers.ContentLength?.ToString() ?? "unknown - would be chunked"}");

        // Dynu's reason, in every shape it may arrive in - the 2026-12-21 failure showed none of it.
        static string? Err(int http, string body)
        {
            System.Text.Json.Nodes.JsonNode? node = null;
            try { node = string.IsNullOrEmpty(body) ? null : System.Text.Json.Nodes.JsonNode.Parse(body); } catch { }
            return DynuDns.ErrorIn(http, node, body)?.Message;
        }
        var top = Err(501, "{\"statusCode\":501,\"type\":\"Argument Exception\",\"message\":\"Invalid TTL.\"}");
        var nested = Err(501, "{\"statusCode\":501,\"exception\":{\"statusCode\":501,\"type\":\"Argument Exception\",\"message\":\"Invalid.\"}}");
        var inBody = Err(200, "{\"statusCode\":501,\"type\":\"Argument Exception\",\"message\":\"Invalid.\"}");
        Check("certificate: Dynu's reason is shown whether it sits at the top of the body or under exception",
            top == "HTTP 501 - Argument Exception: Invalid TTL." && nested == "HTTP 501 - Argument Exception: Invalid.", $"{top} | {nested}");
        Check("certificate: a refusal Dynu reports only in the body, under HTTP 200, is still a refusal",
            inBody == "HTTP 501 - Argument Exception: Invalid.", inBody);
        Check("certificate: an answer with no reason in it shows its own start, never just a number",
            Err(501, "<html>oops</html>") == "HTTP 501 - <html>oops</html>" && Err(501, "") == "HTTP 501 - nothing");
        Check("certificate: a successful Dynu answer is not mistaken for a refusal",
            Err(200, "{\"statusCode\":200,\"id\":7}") is null && Err(200, "{\"id\":7}") is null);

        // A DNS answer built by hand: one TXT record, the name compressed back to the question.
        var query = DnsTxt.Build("_acme-challenge.mpms.aptcams.com", 16, out var id);
        var answer = new List<byte>(query);
        answer[2] = 0x81; answer[3] = 0x80; answer[7] = 1;
        answer.AddRange([0xC0, 0x0C, 0, 16, 0, 1, 0, 0, 0, 60]);
        var txt = System.Text.Encoding.ASCII.GetBytes("lCM7cZyQXcVHK2nnW3jjAhNT3Fvm18UN-kWZZknKoYM");
        answer.AddRange([0, (byte)(txt.Length + 1), (byte)txt.Length]);
        answer.AddRange(txt);
        var read = DnsTxt.Parse(answer.ToArray(), id, 16).Select(DnsTxt.ReadTxt).ToList();
        Check("certificate: a TXT answer is read back, and someone else's answer is not",
            read.SequenceEqual(["lCM7cZyQXcVHK2nnW3jjAhNT3Fvm18UN-kWZZknKoYM"])
            && DnsTxt.Parse(answer.ToArray(), (ushort)(id ^ 1), 16).Count == 0, string.Join(",", read));
    }

    private static void EachVendorAnswerIsReadForWhatItCarries()
    {
        var sadp = CameraFinder.ParseSadp("""
            <?xml version="1.0" encoding="UTF-8"?>
            <ProbeMatch><Uuid>812C8581-ABF9-42A2-99C4-B42363651387</Uuid><Types>inquiry</Types>
            <DeviceType>141837</DeviceType><DeviceDescription>DS-2CD2385FWD-I</DeviceDescription>
            <DeviceSN>DS-2CD2385FWD-I20171121AAWR135772205</DeviceSN><CommandPort>8000</CommandPort>
            <MAC>b4-a3-82-5f-2a-d0</MAC><IPv4Address>192.168.20.27</IPv4Address><DHCP>false</DHCP>
            <SoftwareVersion>V5.5.3build 171025</SoftwareVersion><Activated>true</Activated></ProbeMatch>
            """, "192.168.20.27");
        Check("SADP: model, MAC, firmware and activation off a Hikvision's answer",
            sadp is { Model: "DS-2CD2385FWD-I", Activated: true, Dhcp: false, Firmware: "V5.5.3build 171025" }
            && CameraFinder.NormaliseMac(sadp.Mac) == "B4:A3:82:5F:2A:D0", sadp?.Model);

        // Our own probe comes back on the same multicast group, and is not a camera.
        Check("SADP: our own question echoing back on the group is not an answer",
            CameraFinder.ParseSadp("<?xml version=\"1.0\"?><Probe><Uuid>X</Uuid><Types>inquiry</Types></Probe>", "192.168.20.19") is null);

        var json = """{"mac":"fc:b6:9d:cc:37:78","method":"client.notifyDevInfo","params":{"deviceInfo":{"DeviceType":"IPC-Color4K-T-2.8mm","IPv4Address":{"DhcpEnable":false,"IPAddress":"192.168.20.26"},"SerialNo":"8J042A6PAGA60AF","Version":"3.000.0000000.20.R"}}}""" + "\n";
        var body = System.Text.Encoding.ASCII.GetBytes(json);
        var head = new byte[32];
        head[0] = 0x20; System.Text.Encoding.ASCII.GetBytes("DHIP").CopyTo(head, 4);
        BitConverter.GetBytes(body.Length).CopyTo(head, 16);
        var dahua = CameraFinder.ParseDahua([.. head, .. body], "192.168.20.26");
        Check("Dahua: model, serial, MAC and the address it states for itself",
            dahua is { Address: "192.168.20.26", Model: "IPC-Color4K-T-2.8mm", Serial: "8J042A6PAGA60AF", Dhcp: false }
            && CameraFinder.NormaliseMac(dahua.Mac) == "FC:B6:9D:CC:37:78", dahua?.Model);
        Check("Dahua: a packet without the DHIP header is not an answer",
            CameraFinder.ParseDahua(body, "192.168.20.26") is null);

        // cam-31's 388-byte answer, every non-zero byte where the camera put it.
        var r = new byte[388];
        r[0x33] = 0x02; r[0x34] = 0x01; r[0x36] = 0x01; r[0x38] = 0x29; r[0x39] = 0x01;
        System.Text.Encoding.ASCII.GetBytes("IPC").CopyTo(r, 0x3A);
        Convert.FromHexString("EC71DB981B26").CopyTo(r, 0x50);
        Convert.FromHexString("AAAA0000").CopyTo(r, 0x68);
        System.Text.Encoding.ASCII.GetBytes("192.168.20.31").CopyTo(r, 0x6C);
        r[0x80] = 0x28; r[0x81] = 0x23;
        System.Text.Encoding.ASCII.GetBytes("1stGarage").CopyTo(r, 0x84);
        System.Text.Encoding.ASCII.GetBytes("XCPTP085443EJLNB").CopyTo(r, 0xE4);
        var reolink = CameraFinder.ParseReolink(r, "192.168.20.31");
        Check("Reolink: MAC, address, the camera's own name and its UID off a fixed record",
            reolink is { Address: "192.168.20.31", Model: "IPC", Name: "1stGarage", Serial: "XCPTP085443EJLNB" }
            && CameraFinder.NormaliseMac(reolink.Mac) == "EC:71:DB:98:1B:26", reolink?.Name);
        Check("Reolink: a record with no address in it is not an answer",
            CameraFinder.ParseReolink(new byte[388], "192.168.20.31") is null);
    }

    private static void TheFindListIsOneRowPerCameraAndKnowsWhichAreAdded()
    {
        var config = new OpenTrueViewConfig
        {
            Cameras =
            [
                new CameraConfig { Id = "cam-31", Name = "GARAGE BAY 2", Host = "192.168.20.31", Mac = "EC:71:DB:98:1B:26" },
                // Moved address under DHCP: still the same camera, by its MAC.
                new CameraConfig { Id = "cam-26", Name = "FRONT ENTRY", Host = "192.168.20.99", Mac = "FC:B6:9D:CC:37:78" },
                new CameraConfig { Id = "cam-17", Name = "OFFICE 1", Host = "192.168.20.17" },
            ]
        };

        var answers = new[]
        {
            new FoundCamera { Address = "192.168.20.26", OpenPorts = [80, 554, 37777], FoundBy = [CameraFinder.BySweep] },
            new FoundCamera { Address = "192.168.20.26", Model = "IP Camera", OnvifUrl = "http://192.168.20.26/onvif/device_service", FoundBy = [CameraFinder.ByOnvif] },
            new FoundCamera { Address = "192.168.20.26", Vendor = "Dahua family", Model = "IPC-Color4K-T-2.8mm", Mac = "fc:b6:9d:cc:37:78", FoundBy = [CameraFinder.ByDahua] },
            new FoundCamera { Address = "192.168.20.26", FoundBy = [CameraFinder.BySsdp] },
            new FoundCamera { Address = "192.168.20.31", Vendor = "Reolink", Mac = "EC71DB981B26", FoundBy = [CameraFinder.ByReolink] },
            new FoundCamera { Address = "192.168.20.17", OpenPorts = [554, 80, 8000], FoundBy = [CameraFinder.BySweep] },
            new FoundCamera { Address = "192.168.20.28", Vendor = "Dahua family", FoundBy = [CameraFinder.ByDahua] },
        };

        var rows = CameraFinder.Merge(answers, config);
        var r26 = rows.FirstOrDefault(r => r.Address == "192.168.20.26");

        Check("four answers about one address are one row", rows.Count == 4, $"{rows.Count} rows");
        Check("the vendor's own model outranks ONVIF's generic one",
            r26?.Model == "IPC-Color4K-T-2.8mm", r26?.Model);
        Check("a camera whose address moved is still recognised by its MAC",
            r26?.ConfiguredAs == "cam-26", r26?.ConfiguredAs);
        Check("every method that found it is listed, vendor first and the sweep last",
            r26 is not null && r26.FoundBy.SequenceEqual([CameraFinder.ByDahua, CameraFinder.ByOnvif, CameraFinder.BySsdp, CameraFinder.BySweep]),
            r26 is null ? null : string.Join(", ", r26.FoundBy));

        // Port 8000 open is what made the sweep call the Reolinks and cam-17 "Hikvision". It must
        // never become a vendor here.
        var r17 = rows.First(r => r.Address == "192.168.20.17");
        Check("a camera only the sweep found has no vendor rather than a guessed one",
            r17.Vendor is null && r17.ConfiguredAs == "cam-17", r17.Vendor ?? "no vendor");
        Check("a camera nobody has added says so",
            rows.First(r => r.Address == "192.168.20.28").ConfiguredAs is null);
        Check("rows are in address order",
            rows.Select(r => r.Address).SequenceEqual(["192.168.20.17", "192.168.20.26", "192.168.20.28", "192.168.20.31"]));
    }

    private static void Check(string label, bool ok, string? detail = null)
    {
        if (!ok) _failures++;
        var mark = ok ? "PASS" : "FAIL";
        Console.WriteLine($"  [{mark}] {label}{(detail is null ? "" : $"  ({detail})")}");
    }
}
