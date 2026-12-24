using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Remotely.Agent.Services;
using Remotely.Agent.Services.Linux;
using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;

namespace Remotely.Agent.Tests;

[TestClass]
public class UpdateFailureTests
{
    // L'ETag est noté avant le téléchargement : gardé après un 502 ou un 504, le poste se croirait à jour.
    [TestMethod]
    public async Task TelechargementRate_OublieLEtag()
    {
        var etagPath = Path.Combine(AppContext.BaseDirectory, "etag.txt");
        await File.WriteAllTextAsync(etagPath, "\"nouveau\"");
        var downloader = new Mock<IUpdateDownloader>();
        downloader.Setup(x => x.DownloadFile(It.IsAny<string>(), It.IsAny<string>()))
            .ThrowsAsync(new HttpRequestException("504 (Gateway Time-out)"));
        var updater = new UpdaterLinux(ShellTimeoutTests.Config("http://localhost"), downloader.Object,
            Mock.Of<IHttpClientFactory>(), NullLogger<UpdaterLinux>.Instance);

        await updater.InstallLatestVersion();

        Assert.IsFalse(File.Exists(etagPath));
    }
}
