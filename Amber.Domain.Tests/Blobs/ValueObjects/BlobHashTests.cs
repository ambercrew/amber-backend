using Amber.Domain.Blobs.ValueObjects;

namespace Amber.Domain.Tests.Blobs.ValueObjects;

[TestClass]
public class BlobHashTests
{
    private const string ValidHash =
        "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";

    [TestMethod]
    [DataRow("")]
    [DataRow("9f86d081")]
    [DataRow("zf86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08")]
    [DataRow("9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a0800")]
    [DataRow("../../etc/passwd")]
    public void New_InvalidHash_ThrowsInvalidOperationException(string value)
    {
        // Act & Assert

        Assert.ThrowsExactly<InvalidOperationException>(() =>
        {
            var _ = new BlobHash(value);
        });
    }

    [TestMethod]
    public void New_UppercaseHash_StoresLowercase()
    {
        // Act

        var actual = new BlobHash(ValidHash.ToUpperInvariant());

        // Assert

        actual.Value.Should().Be(ValidHash);
        actual.Should().Be(new BlobHash(ValidHash));
    }
}
