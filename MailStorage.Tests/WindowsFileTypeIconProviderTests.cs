using System.Buffers.Binary;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class WindowsFileTypeIconProviderTests
{
    [Test]
    public void Returns_And_Caches_A_Sixteen_Pixel_Png_For_A_Windows_File_Type()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("Windows file associations are required.");
            return;
        }

        using var provider = new WindowsFileTypeIconProvider(NullLogger<WindowsFileTypeIconProvider>.Instance);
        var png = provider.GetPng("txt");
        Assert.That(png, Is.Not.Null);
        var bytes = png!.AsSpan();
        Assert.That(bytes.Length, Is.GreaterThanOrEqualTo(24));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(bytes[..8].ToArray(), Is.EqualTo(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
            Assert.That(BinaryPrimitives.ReadInt32BigEndian(bytes.Slice(16, 4)), Is.EqualTo(16));
            Assert.That(BinaryPrimitives.ReadInt32BigEndian(bytes.Slice(20, 4)), Is.EqualTo(16));
            Assert.That(provider.GetPng("TXT"), Is.SameAs(png));
            Assert.That(provider.GetPng("../txt"), Is.Null);
        }
    }
}
