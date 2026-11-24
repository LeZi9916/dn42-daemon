using Dn42Daemon.Core.Project;

namespace Dn42Daemon.Frontend.Services
{
    public sealed class ProjectService : IProjectService
    {
        public ProjectSnapshot? Snapshot { get; private set; }

        public string? ProjectRoot { get; private set; }

        public bool IsLoaded => Snapshot is not null && ProjectRoot is not null;

        public bool IsDirty { get; private set; }

        public IReadOnlyList<string> ImportWarnings { get; private set; } = [];

        public string StatusMessage { get; private set; } = "尚未加载项目。";

        public event EventHandler? DirtyChanged;

        public void Load(string projectRoot)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);
            var root = Path.GetFullPath(projectRoot);
            var snapshot = ProjectStore.Load(root);

            Snapshot = snapshot;
            ProjectRoot = root;
            ImportWarnings = [];
            IsDirty = false;
            StatusMessage = $"已加载项目 {snapshot.Project.Name}：{snapshot.Nodes.Count} 个节点，{snapshot.GlobalBlocks.Blocks.Count} 个全局块。";
        }

        public IReadOnlyList<string> Import(string refsRoot, string projectRoot)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(refsRoot);
            ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);

            var root = Path.GetFullPath(projectRoot);
            var refsFullPath = Path.GetFullPath(refsRoot);
            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            var refsPrefix = refsFullPath.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (string.Equals(root, refsFullPath, comparison) || root.StartsWith(refsPrefix, comparison))
            {
                throw new InvalidOperationException("项目目录不能位于 refs 目录内，请选择其他目录。");
            }

            var imported = ProjectStore.Import(refsRoot, root);
            var snapshot = ProjectStore.Load(root);

            Snapshot = snapshot;
            ProjectRoot = root;
            ImportWarnings = [.. imported.Warnings];
            IsDirty = false;
            StatusMessage = $"已从 refs 导入 {snapshot.Nodes.Count} 个节点（{ImportWarnings.Count} 条警告）。";
            return ImportWarnings;
        }

        public void Save()
        {
            if (Snapshot is null || ProjectRoot is null)
            {
                throw new InvalidOperationException("尚未加载项目，无法保存。");
            }

            ProjectStore.Save(ProjectRoot, Snapshot);
            IsDirty = false;
            StatusMessage = $"项目已保存：{ProjectRoot}";
        }

        public void MarkDirty()
        {
            if (Snapshot is null || IsDirty)
            {
                return;
            }

            IsDirty = true;
            DirtyChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
