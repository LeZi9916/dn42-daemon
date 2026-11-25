using Dn42Daemon.Contracts.Models;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for audit view model.
    /// </summary>
    public sealed class AuditViewModelTests
    {
        /// <summary>
        /// Refresh loads audit entries chain status and generations.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task RefreshLoadsAuditEntriesChainStatusAndGenerations()
        {
            using var session = new FrontendTestSession();
            var audit = session.Audit;
            var fake = session.Connection;
            fake.Audit = new AuditResponse
            {
                ChainValid = true,
                ChainLength = 1,
                Entries =
                [
                    new AuditEntry
                    {
                        Timestamp = DateTimeOffset.UtcNow,
                        Actor = "pgp:ADMIN",
                        AuthMethod = "session",
                        RequestId = "req-1",
                        OperationId = "op-1",
                        NodeName = "cn1",
                        Action = "apply",
                        BaseGeneration = 4,
                        TargetGeneration = 5,
                        ChangedFiles = 3,
                        ChangedResources = 2,
                        Result = "succeeded",
                        DurationMilliseconds = 120,
                        Hash = new string('a', 64),
                        PreviousHash = new string('b', 64)
                    }
                ]
            };
            fake.Generations.Add(new GenerationSummary
            {
                Generation = 5,
                GenerationId = "gen-5",
                CreatedAt = DateTimeOffset.UtcNow,
                Actor = "pgp:ADMIN",
                BirdConfHash = new string('a', 64),
                BlockCount = 2,
                AssetCount = 1
            });

            await audit.RefreshCommand.ExecuteAsync(null);

            Assert.False(audit.HasError);
            Assert.True(audit.ChainValid);
            Assert.Contains("校验通过", audit.ChainSummary, StringComparison.Ordinal);
            var entry = Assert.Single(audit.AuditEntries);
            Assert.Equal("apply", entry.Action);
            Assert.Equal("4 → 5", entry.GenerationLabel);
            Assert.Equal("成功", entry.ResultLabel);

            var generation = Assert.Single(audit.Generations);
            Assert.Equal(5, generation.Generation);
            Assert.Same(generation, audit.SelectedGeneration);
        }

        /// <summary>
        /// Loading generation content uses blobs and reports missing ones.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task LoadingGenerationContentUsesBlobsAndReportsMissingOnes()
        {
            using var session = new FrontendTestSession();
            var audit = session.Audit;
            var fake = session.Connection;
            var content = "define OWNIP = 172.20.0.1;\n";
            var hash = Dn42Daemon.Contracts.Hashing.ContentHash.Sha256Hex(content);
            var missingHash = new string('c', 64);
            fake.Generations.Add(new GenerationSummary
            {
                Generation = 7,
                GenerationId = "gen-7",
                CreatedAt = DateTimeOffset.UtcNow,
                Actor = "admin",
                BirdConfHash = hash,
                BlockCount = 1,
                AssetCount = 1
            });
            fake.GenerationRecords[7] = new GenerationRecord
            {
                Generation = 7,
                GenerationId = "gen-7",
                CreatedAt = DateTimeOffset.UtcNow,
                Actor = "admin",
                BirdConfHash = hash,
                Blocks =
                [
                    new BirdBlockDescriptor
                    {
                        Id = "node.id",
                        Scope = BirdBlockScope.Node,
                        Kind = BirdBlockKind.Defines,
                        Order = 10,
                        Sha256 = hash,
                        Size = content.Length
                    }
                ],
                Assets =
                [
                    new BirdAssetDescriptor
                    {
                        Id = "asset1",
                        Path = "assets/asset1",
                        Sha256 = missingHash,
                        Size = 4
                    }
                ]
            };
            fake.Files[hash] = System.Text.Encoding.UTF8.GetBytes(content);

            await audit.RefreshCommand.ExecuteAsync(null);
            Assert.NotNull(audit.SelectedGeneration);
            await audit.LoadGenerationContentCommand.ExecuteAsync(null);

            Assert.True(audit.HasGenerationDetail);
            Assert.Contains("代次：        7", audit.GenerationDetail, StringComparison.Ordinal);
            Assert.Equal(2, audit.GenerationFiles.Count);
            Assert.Contains(content, audit.GenerationFiles[0].Content, StringComparison.Ordinal);
            Assert.Contains("内容缺失", audit.GenerationFiles[1].Content, StringComparison.Ordinal);
            Assert.Contains("缺失", audit.GenerationContentSummary, StringComparison.Ordinal);
        }

        /// <summary>
        /// Rollback requires confirmation and refreshes generations.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task RollbackRequiresConfirmationAndRefreshesGenerations()
        {
            using var session = new FrontendTestSession();
            var audit = session.Audit;
            var fake = session.Connection;
            fake.Generations.Add(new GenerationSummary
            {
                Generation = 3,
                GenerationId = "gen-3",
                CreatedAt = DateTimeOffset.UtcNow,
                Actor = "admin",
                BirdConfHash = new string('d', 64)
            });

            await audit.RefreshCommand.ExecuteAsync(null);
            Assert.Equal(0, fake.GenerationRollbackCount);

            session.Dialogs.ConfirmResult = false;
            await audit.RollbackToGenerationCommand.ExecuteAsync(null);
            Assert.Equal(0, fake.GenerationRollbackCount);

            session.Dialogs.ConfirmResult = true;
            await audit.RollbackToGenerationCommand.ExecuteAsync(null);
            Assert.Equal(1, fake.GenerationRollbackCount);
            Assert.False(audit.HasError);
        }

        /// <summary>
        /// Invalid chain is surfaced.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task InvalidChainIsSurfaced()
        {
            using var session = new FrontendTestSession();
            var audit = session.Audit;
            session.Connection.Audit = new AuditResponse
            {
                ChainValid = false,
                ChainLength = 12,
                ChainError = "line 4 hash mismatch"
            };

            await audit.RefreshCommand.ExecuteAsync(null);

            Assert.True(audit.ChainInvalid);
            Assert.Contains("line 4 hash mismatch", audit.ChainSummary, StringComparison.Ordinal);
        }
    }
}
