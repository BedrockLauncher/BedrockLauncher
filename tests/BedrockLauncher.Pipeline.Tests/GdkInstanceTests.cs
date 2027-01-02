using System.Diagnostics;
using BedrockLauncher.Handlers;
using Xunit;

namespace BedrockLauncher.Pipeline.Tests
{
    public sealed class GdkInstanceTests : IDisposable
    {
        private readonly string userProfile = Path.Combine(Path.GetTempPath(), "bl-instance-" + Guid.NewGuid().ToString("N"));

        public GdkInstanceTests() => Directory.CreateDirectory(userProfile);

        public void Dispose() => Directory.Delete(userProfile, true);

        [Fact]
        public void Finds_the_recorded_game_while_it_runs()
        {
            using Process current = Process.GetCurrentProcess();
            Record($"{current.Id} {current.StartTime.ToFileTimeUtc()}");

            using Process running = GdkInstance.FindRunning(userProfile);

            Assert.Equal(current.Id, running?.Id);
        }

        [Fact]
        public void Ignores_another_process_that_got_the_same_id()
        {
            using Process current = Process.GetCurrentProcess();
            Record($"{current.Id} {current.StartTime.AddMinutes(-5).ToFileTimeUtc()}");

            Assert.Null(GdkInstance.FindRunning(userProfile));
        }

        [Theory]
        [InlineData("")]
        [InlineData("not a record")]
        [InlineData("2147483646 1")]
        public void Treats_an_unusable_record_as_not_running(string record)
        {
            Record(record);

            Assert.Null(GdkInstance.FindRunning(userProfile));
        }

        [Fact]
        public void Treats_a_missing_record_as_not_running()
        {
            Assert.Null(GdkInstance.FindRunning(userProfile));
        }

        private void Record(string text) => File.WriteAllText(Path.Combine(userProfile, "process.txt"), text);
    }
}
