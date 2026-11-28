using WpfGram.Media;

namespace WpfGram.Tests;

public class WaveformTests
{
    [Fact]
    public void Unpack_reads_5_bit_values_little_endian()
    {
        // value 0 = bits 0..4, value 1 = bits 5..9 (spans byte 0 and byte 1).
        Assert.Equal(new[] { 31, 0, 0 }, Waveform.Unpack(new byte[] { 0x1F, 0x00 }));
        Assert.Equal(new[] { 0, 31, 0 }, Waveform.Unpack(new byte[] { 0xE0, 0x03 }));
        // 0b_00000_10101_00001 → values 1, 21, 0
        Assert.Equal(new[] { 1, 21, 0 }, Waveform.Unpack(new byte[] { 0b1010_0001, 0b0000_0010 }));
    }

    [Fact]
    public void Unpack_of_nothing_is_empty()
    {
        Assert.Empty(Waveform.Unpack(null));
        Assert.Empty(Waveform.Unpack(Array.Empty<byte>()));
    }

    [Fact]
    public void Telegram_size_100_values_in_63_bytes()
    {
        var packed = Waveform.Pack(Enumerable.Range(0, 100).Select(i => i % 32).ToArray());
        Assert.Equal(63, packed.Length);
        Assert.Equal(100, Waveform.Unpack(packed).Length);
    }

    [Fact]
    public void Pack_and_Unpack_round_trip()
    {
        var random = new Random(42);
        var values = Enumerable.Range(0, 100).Select(_ => random.Next(0, 32)).ToArray();

        var unpacked = Waveform.Unpack(Waveform.Pack(values));

        Assert.Equal(values, unpacked.Take(values.Length));
    }

    [Fact]
    public void Pack_clamps_out_of_range_values()
    {
        Assert.Equal(new[] { 31, 0 }, Waveform.Unpack(Waveform.Pack(new[] { 99, -5 })).Take(2));
    }

    [Fact]
    public void ToBars_takes_the_peak_of_each_bucket_scaled_to_the_loudest()
    {
        var bars = Waveform.ToBars(new[] { 0, 10, 5, 20, 2, 2 }, 3);
        Assert.Equal(new[] { 0.5, 1.0, 0.1 }, bars.Select(b => Math.Round(b, 3)));
    }

    [Fact]
    public void ToBars_stretches_short_input_and_handles_silence()
    {
        Assert.Equal(new[] { 1.0, 1.0, 0.5, 0.5 }, Waveform.ToBars(new[] { 30, 15 }, 4));
        Assert.Equal(new double[3], Waveform.ToBars(new[] { 0, 0 }, 3));
        Assert.Equal(new double[2], Waveform.ToBars(Array.Empty<int>(), 2));
        Assert.Empty(Waveform.ToBars(new[] { 5 }, 0));
    }

    [Fact]
    public void FromPeaks_resamples_and_scales_to_31()
    {
        var values = Waveform.FromPeaks(new[] { 0.1f, 0.5f, 0.25f, 0f }, 2);
        Assert.Equal(new[] { 31, 16 }, values); // peaks 0.5 and 0.25 of max 0.5

        Assert.Equal(new int[100], Waveform.FromPeaks(Array.Empty<float>()));
        Assert.Equal(new int[3], Waveform.FromPeaks(new[] { 0f, 0f }, 3));
    }
}

public class FileSafetyTests
{
    [Theory]
    [InlineData("setup.exe")]
    [InlineData("SCRIPT.PS1")]
    [InlineData("run.bat")]
    [InlineData("x.cmd")]
    [InlineData("a.vbs")]
    [InlineData("a.js")]
    [InlineData("p.msi")]
    [InlineData("s.scr")]
    [InlineData("link.lnk")]
    [InlineData("app.hta")]
    [InlineData("C:\\Users\\me\\files\\documents\\tool.exe")]
    [InlineData("trailing.exe.")]        // Windows ignores trailing dots
    [InlineData("trailing.exe  ")]
    [InlineData("invoice\u202Efdp.exe")]  // shows as "invoiceexe.pdf"
    [InlineData("notes.txt:evil.exe")]   // alternate data stream
    public void Dangerous_files_are_detected(string name)
    {
        Assert.True(FileSafety.IsDangerous(name));
    }

    [Theory]
    [InlineData("photo.jpg")]
    [InlineData("report.pdf")]
    [InlineData("archive.zip")]
    [InlineData("song.mp3")]
    [InlineData("exe")]
    [InlineData("")]
    [InlineData(null)]
    public void Ordinary_files_are_not_dangerous(string? name)
    {
        Assert.False(FileSafety.IsDangerous(name));
    }

    [Fact]
    public void Sanitize_removes_bidi_tricks_so_the_real_extension_shows()
    {
        Assert.Equal("invoicefdp.exe", FileSafety.SanitizeFileName("invoice\u202Efdp.exe"));
    }

    [Theory]
    [InlineData("..\\..\\Windows\\evil.dll", ".._.._Windows_evil.dll")]
    [InlineData("a/b:c*d?.txt", "a_b_c_d_.txt")]
    [InlineData("name.txt...  ", "name.txt")]
    [InlineData("tab\tand\nnewline.doc", "tabandnewline.doc")]
    [InlineData("CON.txt", "_CON.txt")]
    [InlineData("nul", "_nul")]
    [InlineData("   ", "file")]
    [InlineData(null, "file")]
    [InlineData("..", "file")]
    public void Sanitize_makes_one_safe_path_component(string? input, string expected)
    {
        Assert.Equal(expected, FileSafety.SanitizeFileName(input));
    }

    [Fact]
    public void Sanitize_shortens_long_names_keeping_the_extension()
    {
        string result = FileSafety.SanitizeFileName(new string('a', 300) + ".pdf", maxLength: 50);
        Assert.Equal(50, result.Length);
        Assert.EndsWith(".pdf", result);
    }
}

public class MediaFilesTests
{
    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(7, "0:07")]
    [InlineData(65.9, "1:05")]
    [InlineData(750, "12:30")]
    [InlineData(3723, "1:02:03")]
    [InlineData(-3, "0:00")]
    public void FormatDuration(double seconds, string expected) => Assert.Equal(expected, MediaFiles.FormatDuration(seconds));

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(5 * 1024 * 1024, "5 MB")]
    [InlineData(123L * 1024 * 1024, "123 MB")]
    [InlineData(1288490189L, "1.2 GB")]
    public void FormatSize(long bytes, string expected) => Assert.Equal(expected, MediaFiles.FormatSize(bytes));

    [Fact]
    public void FormatProgress_caps_at_the_total()
    {
        Assert.Equal("1 MB / 2 MB", MediaFiles.FormatProgress(1024 * 1024, 2 * 1024 * 1024));
        Assert.Equal("2 MB / 2 MB", MediaFiles.FormatProgress(3 * 1024 * 1024, 2 * 1024 * 1024));
        Assert.Equal("10 KB", MediaFiles.FormatProgress(10 * 1024, 0));
    }

    [Theory]
    [InlineData("a.JPG", MediaKind.Photo)]
    [InlineData("a.png", MediaKind.Photo)]
    [InlineData("a.mp4", MediaKind.Video)]
    [InlineData("a.MOV", MediaKind.Video)]
    [InlineData("a.gif", MediaKind.Document)]
    [InlineData("a.pdf", MediaKind.Document)]
    [InlineData("noext", MediaKind.Document)]
    public void KindOf(string path, MediaKind expected) => Assert.Equal(expected, MediaFiles.KindOf(path));

    [Fact]
    public void PlanSend_groups_media_into_albums_of_ten_and_sends_files_alone()
    {
        var paths = Enumerable.Range(1, 12).Select(i => $"p{i}.jpg").Append("doc.pdf").Append("v.mp4").ToList();

        var batches = MediaFiles.PlanSend(paths, asMedia: true);

        Assert.Equal(3, batches.Count);
        Assert.Equal("doc.pdf", Assert.Single(batches[0].Items).Path);
        Assert.False(batches[0].AsAlbum);
        Assert.Equal(10, batches[1].Items.Count);
        Assert.True(batches[1].AsAlbum);
        Assert.Equal(new[] { "p11.jpg", "p12.jpg", "v.mp4" }, batches[2].Items.Select(i => i.Path));
        Assert.True(batches[2].AsAlbum);
    }

    [Fact]
    public void PlanSend_single_photo_is_not_an_album_and_as_files_everything_is_a_document()
    {
        var one = Assert.Single(MediaFiles.PlanSend(new[] { "a.png" }, asMedia: true));
        Assert.False(one.AsAlbum);
        Assert.Equal(MediaKind.Photo, one.Items[0].Kind);

        var asFiles = MediaFiles.PlanSend(new[] { "a.png", "b.mp4", " " }, asMedia: false);
        Assert.Equal(2, asFiles.Count);
        Assert.All(asFiles, b => Assert.Equal(MediaKind.Document, b.Items[0].Kind));
    }

    private sealed record Msg(long Id, bool IsVoice);

    [Fact]
    public void NextNewerIndex_finds_the_next_voice_towards_the_newest()
    {
        // Newest first: 50 (voice), 40 (text), 30 (voice, playing), 20 (voice)
        var list = new[] { new Msg(50, true), new Msg(40, false), new Msg(30, true), new Msg(20, true) };

        Assert.Equal(0, MediaFiles.NextNewerIndex(list, m => m.Id, m => m.IsVoice, 30));
        Assert.Equal(2, MediaFiles.NextNewerIndex(list, m => m.Id, m => m.IsVoice, 20));
        Assert.Equal(-1, MediaFiles.NextNewerIndex(list, m => m.Id, m => m.IsVoice, 50)); // newest: nothing after it
        Assert.Equal(-1, MediaFiles.NextNewerIndex(list, m => m.Id, m => m.IsVoice, 99)); // not loaded
    }
}

public class OpusPacketTests
{
    [Theory]
    [InlineData(new byte[] { 0x0 << 3 }, 480)]            // SILK 10 ms, 1 frame
    [InlineData(new byte[] { (1 << 3) }, 960)]            // SILK 20 ms
    [InlineData(new byte[] { (3 << 3) }, 2880)]           // SILK 60 ms
    [InlineData(new byte[] { (13 << 3) }, 960)]           // hybrid 20 ms
    [InlineData(new byte[] { (16 << 3) }, 120)]           // CELT 2.5 ms
    [InlineData(new byte[] { (19 << 3) }, 960)]           // CELT 20 ms
    [InlineData(new byte[] { (19 << 3) | 1 }, 1920)]      // 2 frames
    [InlineData(new byte[] { (19 << 3) | 2 }, 1920)]      // 2 frames, different sizes
    [InlineData(new byte[] { (19 << 3) | 3, 3 }, 2880)]   // code 3: 3 frames
    [InlineData(new byte[] { (3 << 3) | 3, 2 }, 5760)]    // 2 × 60 ms = 120 ms, the maximum
    public void Packet_length_from_the_TOC(byte[] packet, int expected)
    {
        Assert.Equal(expected, OpusPacket.SamplesAt48k(packet));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { (19 << 3) | 3 })]            // code 3 without the frame count byte
    [InlineData(new byte[] { (19 << 3) | 3, 0 })]         // zero frames
    [InlineData(new byte[] { (3 << 3) | 3, 3 })]          // 180 ms: longer than Opus allows
    public void Invalid_packets_are_zero(byte[] packet)
    {
        Assert.Equal(0, OpusPacket.SamplesAt48k(packet));
    }
}
