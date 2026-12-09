using BedrockLauncher.Exceptions;
using BedrockLauncher.Handlers;
using BedrockLauncher.UpdateProcessor.Enums;
using Xunit;

namespace BedrockLauncher.Pipeline.Tests
{
    public class GdkLaunchPipelineTests
    {
        private static GdkLaunchPipeline Pipeline(FakeGdkPlatform platform, List<string> log = null) =>
            new GdkLaunchPipeline(platform, message => log?.Add(message));

        [Fact]
        public async Task ExactInstalledPackageIsReusedWithoutInstalling()
        {
            var required = Identities.Release("1.26.4005.0");
            var platform = new FakeGdkPlatform();
            platform.Installed.Add(FakeGdkPlatform.Package(required));

            InstalledPackageInfo launched = await Pipeline(platform).LaunchAsync(Identities.GdkRequest(required));

            Assert.Equal(required.FullName, launched.FullName);
            Assert.DoesNotContain("Install", platform.Calls);
            Assert.DoesNotContain("Remove", platform.Calls);
            Assert.Contains("Activate:" + required.FullName, platform.Calls);
        }

        [Fact]
        public async Task MissingPackageInstallsExactlyTheRequiredVersion()
        {
            var required = Identities.Release("1.21.12004.0");
            var platform = new FakeGdkPlatform();

            await Pipeline(platform).LaunchAsync(Identities.GdkRequest(required));

            Assert.Equal(new[] { required }, platform.InstallRequests);
        }

        [Fact]
        public async Task NewerInstalledPackageDoesNotReplaceTheRequiredOneAndBlocksLaunch()
        {
            var required = Identities.Release("1.26.4005.0");
            var newer = Identities.Release("1.26.5203.0");
            var platform = new FakeGdkPlatform { ConfirmReplace = false };
            platform.Installed.Add(FakeGdkPlatform.Package(newer));

            var error = await Assert.ThrowsAsync<GdkVersionMismatchException>(
                () => Pipeline(platform).LaunchAsync(Identities.GdkRequest(required)));

            Assert.Equal(required.FullName, error.RequiredPackage);
            Assert.Equal(newer.FullName, error.InstalledPackage);
            Assert.Empty(platform.InstallRequests);
            Assert.DoesNotContain(platform.Calls, call => call.StartsWith("Activate"));
            Assert.Single(platform.Installed, x => x.FullName == newer.FullName);
        }

        [Fact]
        public async Task NewerInstalledPackageIsReplacedByTheRequiredOneOnlyAfterConfirmation()
        {
            var required = Identities.Release("1.26.4005.0");
            var newer = Identities.Release("1.26.5203.0");
            var platform = new FakeGdkPlatform { ConfirmReplace = true };
            platform.Installed.Add(FakeGdkPlatform.Package(newer));

            await Pipeline(platform).LaunchAsync(Identities.GdkRequest(required));

            Assert.Equal(new[] { "Confirm", "Remove", "Install" }, platform.Calls.Where(c => c is "Confirm" or "Remove" or "Install"));
            Assert.Equal(new[] { required }, platform.InstallRequests);
            Assert.Contains("Activate:" + required.FullName, platform.Calls);
        }

        [Fact]
        public async Task OlderInstalledPackageDoesNotSatisfyTheRequirement()
        {
            var required = Identities.Release("1.26.4005.0");
            var older = Identities.Release("1.26.3005.0");
            var platform = new FakeGdkPlatform();
            platform.Installed.Add(FakeGdkPlatform.Package(older));

            await Pipeline(platform).LaunchAsync(Identities.GdkRequest(required));

            Assert.Equal(new[] { required }, platform.InstallRequests);
            Assert.DoesNotContain("Activate:" + older.FullName, platform.Calls);
        }

        [Fact]
        public async Task LaunchNeverPicksTheNewestRegisteredPackage()
        {
            var required = Identities.Release("1.21.12004.0");
            var platform = new FakeGdkPlatform { ConfirmReplace = true };
            platform.Installed.Add(FakeGdkPlatform.Package(Identities.Release("1.26.6000.0")));

            await Pipeline(platform).LaunchAsync(Identities.GdkRequest(required));

            string activation = Assert.Single(platform.Calls, call => call.StartsWith("Activate:"));
            Assert.Equal("Activate:" + required.FullName, activation);
        }

        [Fact]
        public async Task LaunchIsBlockedWhenWindowsInstallsADifferentPackage()
        {
            var required = Identities.Release("1.26.4005.0");
            var platform = new FakeGdkPlatform
            {
                InstallResult = _ => Identities.Release("1.26.5203.0")
            };

            var error = await Assert.ThrowsAsync<GdkVersionMismatchException>(
                () => Pipeline(platform).LaunchAsync(Identities.GdkRequest(required)));

            Assert.Contains("Required GDK: " + required.FullName, error.Message);
            Assert.Contains("Installed GDK: Microsoft.MinecraftUWP_1.26.5203.0_x64__8wekyb3d8bbwe", error.Message);
            Assert.DoesNotContain(platform.Calls, call => call.StartsWith("Activate"));
            Assert.DoesNotContain("Bootstrap", platform.Calls);
        }

        [Fact]
        public async Task WrongArchitectureIsNotAcceptedAsTheRequiredPackage()
        {
            var required = Identities.Release("1.26.4005.0", "x64");
            var platform = new FakeGdkPlatform { ConfirmReplace = false };
            platform.Installed.Add(FakeGdkPlatform.Package(Identities.Release("1.26.4005.0", "arm64")));

            await Assert.ThrowsAsync<GdkVersionMismatchException>(
                () => Pipeline(platform).LaunchAsync(Identities.GdkRequest(required)));

            Assert.Contains("Confirm", platform.Calls);
            Assert.Empty(platform.InstallRequests);
        }

        [Fact]
        public async Task UwpVersionNeverReachesTheGdkPipeline()
        {
            var platform = new FakeGdkPlatform();
            // A GDK package being installed on the system must not matter for a UWP version.
            platform.Installed.Add(FakeGdkPlatform.Package(Identities.Release("1.26.4005.0")));

            var request = new GdkLaunchRequest
            {
                MinecraftVersion = "1.21.30.3",
                PackageType = PackageType.UWP,
                VersionType = VersionType.Release
            };

            await Assert.ThrowsAsync<InvalidOperationException>(() => Pipeline(platform).LaunchAsync(request));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Pipeline(platform).EnsureReadyAsync(request));

            Assert.Empty(platform.Calls);
        }

        [Fact]
        public async Task GdkVersionWithoutRecordedPackageIsNeverResolvedFromInstalledPackages()
        {
            var platform = new FakeGdkPlatform();
            platform.Installed.Add(FakeGdkPlatform.Package(Identities.Release("1.26.4005.0")));

            await Assert.ThrowsAsync<GdkRequirementUnresolvedException>(
                () => Pipeline(platform).LaunchAsync(Identities.GdkRequest(required: null)));

            Assert.Empty(platform.Calls);
        }

        [Fact]
        public async Task ReleaseVersionCannotRequireAPreviewPackage()
        {
            var platform = new FakeGdkPlatform();

            await Assert.ThrowsAsync<GdkRequirementUnresolvedException>(
                () => Pipeline(platform).LaunchAsync(Identities.GdkRequest(Identities.Preview("1.26.6028.0"), VersionType.Release)));

            Assert.Empty(platform.Calls);
        }

        [Fact]
        public async Task PreviewPackageIsResolvedInThePreviewFamilyOnly()
        {
            var required = Identities.Preview("1.26.6028.0");
            var platform = new FakeGdkPlatform();
            // A release package with the same version number is a different family and must be ignored.
            platform.Installed.Add(FakeGdkPlatform.Package(Identities.Release("1.26.6028.0")));

            await Pipeline(platform).LaunchAsync(Identities.GdkRequest(required, VersionType.Preview));

            Assert.Equal(new[] { required }, platform.InstallRequests);
            Assert.Contains(platform.Installed, x => x.FullName == Identities.Release("1.26.6028.0").FullName);
        }

        [Fact]
        public async Task DowngradeErrorIsReportedExplicitlyWhenTheRequiredPackageIsNotRegistered()
        {
            var required = Identities.Release("1.26.4005.0");
            var platform = new FakeGdkPlatform { InstallFailureHResult = GdkLaunchPipeline.ErrorInstallPackageDowngrade };

            var error = await Assert.ThrowsAsync<GdkVersionMismatchException>(
                () => Pipeline(platform).LaunchAsync(Identities.GdkRequest(required)));

            Assert.Contains("0x80073D06", error.Message);
            Assert.DoesNotContain(platform.Calls, call => call.StartsWith("Activate"));
        }

        [Fact]
        public async Task DowngradeErrorWithTheRequiredPackageAlreadyRegisteredReusesIt()
        {
            var required = Identities.Release("1.26.4005.0");
            var platform = new FakeGdkPlatform();
            platform.Installed.Add(FakeGdkPlatform.Package(Identities.Release("1.26.3005.0")));

            // Older installed -> install requested -> Windows reports the downgrade error, but the exact package is
            // registered by then: "already present" is not confused with "refused by Windows".
            var racing = new RacingPlatform(platform, required);
            InstalledPackageInfo launched = await new GdkLaunchPipeline(racing, _ => { }).LaunchAsync(Identities.GdkRequest(required));

            Assert.Equal(required.FullName, launched.FullName);
        }

        [Fact]
        public async Task BootstrapFailureBlocksTheLaunch()
        {
            var required = Identities.Release("1.26.4005.0");
            var platform = new FakeGdkPlatform { BootstrapFailure = new GdkBootstrapException("helper missing") };
            platform.Installed.Add(FakeGdkPlatform.Package(required));

            await Assert.ThrowsAsync<GdkBootstrapException>(
                () => Pipeline(platform).LaunchAsync(Identities.GdkRequest(required)));

            Assert.DoesNotContain(platform.Calls, call => call.StartsWith("Activate"));
        }

        [Fact]
        public async Task LauncherUwpRegistrationOccupyingTheFamilyIsRemovedBeforeInstalling()
        {
            var required = Identities.Release("1.26.4005.0");
            var platform = new FakeGdkPlatform();
            platform.Installed.Add(FakeGdkPlatform.Package(
                Identities.Release("1.21.3003.0"),
                location: FakeGdkPlatform.VersionsFolder + @"\bf5746e4-6844-4124-8bc9-2fb979863c0e",
                developmentMode: true));

            await Pipeline(platform).LaunchAsync(Identities.GdkRequest(required));

            Assert.Contains("RemoveLauncherRegistration", platform.Calls);
            Assert.DoesNotContain("Confirm", platform.Calls);
            Assert.Equal(new[] { required }, platform.InstallRequests);
        }

        [Fact]
        public async Task LooseRegistrationOfTheRequiredPackageIsReplacedByAWindowsInstall()
        {
            // A GDK build registered in development mode from a launcher folder does not run (Gaming Services does
            // not know it), so even the exact identity there is removed and installed through Windows.
            var required = Identities.Release("1.26.3005.0");
            var platform = new FakeGdkPlatform();
            platform.Installed.Add(FakeGdkPlatform.Package(
                required,
                location: FakeGdkPlatform.VersionsFolder + @"\1.26.30.5",
                developmentMode: true));

            InstalledPackageInfo launched = await Pipeline(platform).LaunchAsync(Identities.GdkRequest(required));

            Assert.Contains("RemoveLauncherRegistration", platform.Calls);
            Assert.Equal(new[] { required }, platform.InstallRequests);
            Assert.False(launched.IsDevelopmentMode);
        }

        [Fact]
        public async Task SaveDataIsLinkedAfterValidationAndBeforeActivation()
        {
            var required = Identities.Release("1.26.4005.0");
            var platform = new FakeGdkPlatform();
            platform.Installed.Add(FakeGdkPlatform.Package(required));
            var request = Identities.GdkRequest(required);
            request.InstallationDataPath = @"C:\Launcher\installations\profile\install\packageData";

            await Pipeline(platform).LaunchAsync(request);

            int saveData = platform.Calls.IndexOf("SaveData:" + request.InstallationDataPath);
            Assert.True(saveData > platform.Calls.IndexOf("Bootstrap"));
            Assert.True(saveData < platform.Calls.FindIndex(call => call.StartsWith("Activate:")));
        }

        [Fact]
        public async Task SaveDataIsNotTouchedWhenTheLaunchIsBlocked()
        {
            var platform = new FakeGdkPlatform { ConfirmReplace = false };
            platform.Installed.Add(FakeGdkPlatform.Package(Identities.Release("1.26.5203.0")));
            var request = Identities.GdkRequest(Identities.Release("1.26.4005.0"));
            request.InstallationDataPath = @"C:\Launcher\installations\profile\install\packageData";

            await Assert.ThrowsAsync<GdkVersionMismatchException>(() => Pipeline(platform).LaunchAsync(request));

            Assert.DoesNotContain(platform.Calls, call => call.StartsWith("SaveData:"));
        }

        [Fact]
        public async Task LogShowsRequiredAndInstalledPackages()
        {
            var required = Identities.Release("1.26.4005.0");
            var platform = new FakeGdkPlatform();
            platform.Installed.Add(FakeGdkPlatform.Package(required));
            var log = new List<string>();

            await Pipeline(platform, log).LaunchAsync(Identities.GdkRequest(required));

            Assert.Contains("Package type: GDK", log);
            Assert.Contains("Required GDK: " + required.FullName, log);
            Assert.Contains(log, line => line.StartsWith("Installed GDK: " + required.FullName));
            Assert.Contains("Package validation: OK", log);
            Assert.Contains("Bootstrap: OK", log);
            Assert.Contains("GDK validation: OK", log);
        }

        private const string MissingSplashText =
            "Windows rejected the installation of Microsoft.MinecraftUWP_1.26.6501.0_x64__8wekyb3d8bbwe.msixvc " +
            "on the package volume C:\\Program Files\\WindowsApps (HRESULT 0x80073CF6): Deployment failed: " +
            "AppxManifest.xml(51,27): error 0x80070002: the splash screen image MCSplashScreen.png could not be found.";

        private static GdkDeploymentRejectedException MissingSplashRejection() =>
            new GdkDeploymentRejectedException(MissingSplashText, GdkDeploymentRejectedException.ErrorInstallRegistrationFailure, new Exception());

        [Fact]
        public void MissingFileRejectionIsRecognizedByItsNumbersOnly()
        {
            Assert.True(MissingSplashRejection().IsMissingPackageFile);

            // Windows localizes the text; the numbers are what counts.
            var localized = new GdkDeploymentRejectedException(
                "(HRESULT 0x80073CF6): AppxManifest.xml(51,27): erro 0x80070002: nao foi possivel encontrar a imagem.",
                GdkDeploymentRejectedException.ErrorInstallRegistrationFailure,
                new Exception());
            Assert.True(localized.IsMissingPackageFile);

            // Same HRESULT without the missing-file error, and the missing-file error under another HRESULT.
            Assert.False(new GdkDeploymentRejectedException(
                "(HRESULT 0x80073CF6): error 0x80070005: access denied", GdkDeploymentRejectedException.ErrorInstallRegistrationFailure, new Exception()).IsMissingPackageFile);
            Assert.False(new GdkDeploymentRejectedException(
                "error 0x80070002", GdkLaunchPipeline.ErrorInstallPackageDowngrade, new Exception()).IsMissingPackageFile);
        }

        [Fact]
        public async Task OlderPackageThatWindowsCannotUpdateInPlaceIsReplacedAfterConfirmation()
        {
            var required = Identities.Release("1.26.6501.0");
            var older = Identities.Release("1.26.5203.0");
            var inner = new FakeGdkPlatform { ConfirmReplace = true };
            inner.Installed.Add(FakeGdkPlatform.Package(older));
            var platform = new FailingInstallPlatform(inner, MissingSplashRejection());

            InstalledPackageInfo launched = await new GdkLaunchPipeline(platform, _ => { }).LaunchAsync(Identities.GdkRequest(required));

            Assert.Equal(required.FullName, launched.FullName);
            Assert.Equal(new[] { required, required }, inner.InstallRequests);
            Assert.Equal(new[] { "Query", "Install", "Confirm", "Remove", "Install" }, inner.Calls.Take(5));
            Assert.Single(inner.Installed, x => x.FullName == required.FullName);
        }

        [Fact]
        public async Task DecliningTheReplacementKeepsTheOlderPackageAndReportsWindowsError()
        {
            var required = Identities.Release("1.26.6501.0");
            var older = Identities.Release("1.26.5203.0");
            var inner = new FakeGdkPlatform { ConfirmReplace = false };
            inner.Installed.Add(FakeGdkPlatform.Package(older));
            var platform = new FailingInstallPlatform(inner, MissingSplashRejection());

            var error = await Assert.ThrowsAsync<GdkDeploymentRejectedException>(
                () => new GdkLaunchPipeline(platform, _ => { }).LaunchAsync(Identities.GdkRequest(required)));

            Assert.Contains("0x80070002", error.Message);
            Assert.Single(inner.InstallRequests);
            Assert.DoesNotContain("Remove", inner.Calls);
            Assert.Single(inner.Installed, x => x.FullName == older.FullName);
        }

        [Fact]
        public async Task ReplacementIsTriedOnlyOnceWhenTheCleanInstallIsRejectedToo()
        {
            var required = Identities.Release("1.26.6501.0");
            var older = Identities.Release("1.26.5203.0");
            var inner = new FakeGdkPlatform { ConfirmReplace = true };
            inner.Installed.Add(FakeGdkPlatform.Package(older));
            var platform = new FailingInstallPlatform(inner, MissingSplashRejection(), MissingSplashRejection());

            await Assert.ThrowsAsync<GdkDeploymentRejectedException>(
                () => new GdkLaunchPipeline(platform, _ => { }).LaunchAsync(Identities.GdkRequest(required)));

            Assert.Equal(2, inner.InstallRequests.Count);
            Assert.Single(inner.Calls, call => call == "Remove");
            Assert.Single(inner.Calls, call => call == "Confirm");
        }

        [Fact]
        public async Task MissingFileRejectionOfACleanInstallRemovesNothing()
        {
            var required = Identities.Release("1.26.6501.0");
            var inner = new FakeGdkPlatform { ConfirmReplace = true };
            var platform = new FailingInstallPlatform(inner, MissingSplashRejection());

            await Assert.ThrowsAsync<GdkDeploymentRejectedException>(
                () => new GdkLaunchPipeline(platform, _ => { }).LaunchAsync(Identities.GdkRequest(required)));

            Assert.Single(inner.InstallRequests);
            Assert.DoesNotContain("Confirm", inner.Calls);
            Assert.DoesNotContain("Remove", inner.Calls);
        }

        [Fact]
        public async Task OtherRejectionsOfAnUpdateNeverRemoveTheInstalledPackage()
        {
            var required = Identities.Release("1.26.6501.0");
            var older = Identities.Release("1.26.5203.0");
            var inner = new FakeGdkPlatform { ConfirmReplace = true };
            inner.Installed.Add(FakeGdkPlatform.Package(older));
            var other = new GdkDeploymentRejectedException(
                "(HRESULT 0x80073CF6): error 0x80070005: access denied", GdkDeploymentRejectedException.ErrorInstallRegistrationFailure, new Exception());
            var platform = new FailingInstallPlatform(inner, other);

            await Assert.ThrowsAsync<GdkDeploymentRejectedException>(
                () => new GdkLaunchPipeline(platform, _ => { }).LaunchAsync(Identities.GdkRequest(required)));

            Assert.DoesNotContain("Confirm", inner.Calls);
            Assert.DoesNotContain("Remove", inner.Calls);
            Assert.Single(inner.Installed, x => x.FullName == older.FullName);
        }

        /// <summary>Fails the first install requests with the given rejections, then behaves like the inner platform.</summary>
        private sealed class FailingInstallPlatform : IGdkPlatform
        {
            private readonly FakeGdkPlatform inner;
            private readonly Queue<Exception> failures;

            public FailingInstallPlatform(FakeGdkPlatform inner, params Exception[] failures)
            {
                this.inner = inner;
                this.failures = new Queue<Exception>(failures);
            }

            public IReadOnlyList<InstalledPackageInfo> GetInstalledPackages(string family) => inner.GetInstalledPackages(family);
            public bool IsLauncherOwnedLocation(string location) => inner.IsLauncherOwnedLocation(location);

            public Task InstallExactAsync(GdkLaunchRequest request)
            {
                if (failures.Count == 0)
                    return inner.InstallExactAsync(request);

                inner.Calls.Add("Install");
                inner.InstallRequests.Add(request.RequiredPackage);
                throw failures.Dequeue();
            }

            public Task<bool> ConfirmReplaceAsync(GdkLaunchRequest request, GdkInstallEvaluation evaluation) => inner.ConfirmReplaceAsync(request, evaluation);
            public Task RemovePackageAsync(InstalledPackageInfo package, bool launcherRegistration) => inner.RemovePackageAsync(package, launcherRegistration);
            public void PrepareBootstrap(GdkLaunchRequest request, InstalledPackageInfo package) => inner.PrepareBootstrap(request, package);
            public void RecordInstall(GdkLaunchRequest request, InstalledPackageInfo package) => inner.RecordInstall(request, package);
            public void PrepareSaveData(GdkLaunchRequest request) => inner.PrepareSaveData(request);
            public Task<bool> ActivateAsync(GdkLaunchRequest request, InstalledPackageInfo package) => inner.ActivateAsync(request, package);
        }

        /// <summary>Simulates the package becoming registered while Windows reports a downgrade error.</summary>
        private sealed class RacingPlatform : IGdkPlatform
        {
            private readonly FakeGdkPlatform inner;
            private readonly Handlers.InstalledPackageInfo exact;

            public RacingPlatform(FakeGdkPlatform inner, UpdateProcessor.Classes.GdkPackageIdentity required)
            {
                this.inner = inner;
                exact = FakeGdkPlatform.Package(required);
            }

            public IReadOnlyList<InstalledPackageInfo> GetInstalledPackages(string family) => inner.GetInstalledPackages(family);
            public bool IsLauncherOwnedLocation(string location) => inner.IsLauncherOwnedLocation(location);

            public Task InstallExactAsync(GdkLaunchRequest request)
            {
                inner.Installed.Clear();
                inner.Installed.Add(exact);
                throw new GdkDeploymentRejectedException("downgrade", GdkLaunchPipeline.ErrorInstallPackageDowngrade, new Exception());
            }

            public Task<bool> ConfirmReplaceAsync(GdkLaunchRequest request, GdkInstallEvaluation evaluation) => inner.ConfirmReplaceAsync(request, evaluation);
            public Task RemovePackageAsync(InstalledPackageInfo package, bool launcherRegistration) => inner.RemovePackageAsync(package, launcherRegistration);
            public void PrepareBootstrap(GdkLaunchRequest request, InstalledPackageInfo package) => inner.PrepareBootstrap(request, package);
            public void RecordInstall(GdkLaunchRequest request, InstalledPackageInfo package) => inner.RecordInstall(request, package);
            public void PrepareSaveData(GdkLaunchRequest request) => inner.PrepareSaveData(request);
            public Task<bool> ActivateAsync(GdkLaunchRequest request, InstalledPackageInfo package) => inner.ActivateAsync(request, package);
        }
    }
}
