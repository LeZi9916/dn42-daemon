using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for bird preview view model.
    /// </summary>
    public sealed class BirdPreviewViewModelTests
    {
        /// <summary>
        /// Refresh copies successful result into observable state.
        /// </summary>
        [Fact]
        public void RefreshCopiesSuccessfulResultIntoObservableState()
        {
            var result = new BirdPreviewResult
            {
                Success = true,
                BirdConf = "include \"/etc/bird/blocks/global/defines.conf\";\n",
                BirdConfHash = new string('a', 64),
                EffectiveHash = new string('b', 64),
                BlockCount = 2,
                FileCount = 3,
                DraftCount = 1,
                Warnings = ["全局块被停用。"],
                Summary = "n1 · 2 个块 · 3 个文件"
            };
            var viewModel = new BirdPreviewViewModel(() => result);

            Assert.True(viewModel.IsEmpty);
            Assert.False(viewModel.HasPreview);
            Assert.Equal("—", viewModel.PreviewHash);

            viewModel.Refresh();

            Assert.Equal(result.BirdConf, viewModel.PreviewText);
            Assert.True(viewModel.HasPreview);
            Assert.False(viewModel.IsEmpty);
            Assert.Equal(result.BirdConfHash, viewModel.PreviewHash);
            Assert.Equal(result.EffectiveHash, viewModel.EffectiveHash);
            Assert.Equal(2, viewModel.BlockCount);
            Assert.Equal(3, viewModel.FileCount);
            Assert.Equal(1, viewModel.DraftCount);
            Assert.True(viewModel.IsDirty);
            Assert.False(viewModel.HasError);
            Assert.Empty(viewModel.ErrorText);
            Assert.False(viewModel.IsStale);
            Assert.True(viewModel.HasWarnings);
            Assert.Contains("全局块被停用。", viewModel.WarningsText, StringComparison.Ordinal);
            Assert.Equal(result.Summary, viewModel.StatusText);
            Assert.Same(result, viewModel.LastResult);
            Assert.NotNull(viewModel.RefreshPreviewCommand);
        }

        /// <summary>
        /// Refresh shows failure without throwing.
        /// </summary>
        [Fact]
        public void RefreshShowsFailureWithoutThrowing()
        {
            var viewModel = new BirdPreviewViewModel(() => new BirdPreviewResult
            {
                Success = false,
                ErrorMessage = "节点“n1”还没有任何 Bird 配置块。"
            });

            viewModel.Refresh();

            Assert.True(viewModel.HasError);
            Assert.Equal("节点“n1”还没有任何 Bird 配置块。", viewModel.ErrorText);
            Assert.Empty(viewModel.PreviewText);
            Assert.Equal("—", viewModel.PreviewHash);
            Assert.Equal(0, viewModel.BlockCount);
            Assert.False(viewModel.HasWarnings);
            Assert.Null(viewModel.LastResult);
            Assert.False(viewModel.IsStale);
            Assert.False(viewModel.IsDirty);
        }

        /// <summary>
        /// Refresh converts builder exceptions into error state.
        /// </summary>
        [Fact]
        public void RefreshConvertsBuilderExceptionsIntoErrorState()
        {
            var viewModel = new BirdPreviewViewModel(() => throw new InvalidOperationException("boom"));

            viewModel.Refresh();

            Assert.True(viewModel.HasError);
            Assert.Contains("boom", viewModel.ErrorText, StringComparison.Ordinal);
        }

        /// <summary>
        /// Mark stale keeps preview and clear resets it.
        /// </summary>
        [Fact]
        public void MarkStaleKeepsPreviewAndClearResetsIt()
        {
            var viewModel = new BirdPreviewViewModel(() => new BirdPreviewResult
            {
                Success = true,
                BirdConf = "include \"x\";\n",
                BirdConfHash = new string('c', 64),
                EffectiveHash = new string('d', 64),
                BlockCount = 1,
                FileCount = 2,
                Summary = "n1 · 1 个块 · 2 个文件"
            });
            viewModel.Refresh();

            viewModel.MarkStale("节点变量已修改，请刷新预览。");

            Assert.True(viewModel.IsStale);
            Assert.Equal("节点变量已修改，请刷新预览。", viewModel.StatusText);
            Assert.True(viewModel.HasPreview);

            viewModel.Clear("尚未选择节点。");

            Assert.False(viewModel.IsStale);
            Assert.False(viewModel.HasError);
            Assert.Empty(viewModel.PreviewText);
            Assert.Equal("—", viewModel.EffectiveHash);
            Assert.Equal(0, viewModel.FileCount);
            Assert.Equal("尚未选择节点。", viewModel.StatusText);
            Assert.Null(viewModel.LastResult);
        }
    }
}
