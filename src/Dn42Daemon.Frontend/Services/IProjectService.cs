using Dn42Daemon.Core.Project;

namespace Dn42Daemon.Frontend.Services
{
    public interface IProjectService
    {
        ProjectSnapshot? Snapshot { get; }

        string? ProjectRoot { get; }

        bool IsLoaded { get; }

        bool IsDirty { get; }

        IReadOnlyList<string> ImportWarnings { get; }

        string StatusMessage { get; }

        event EventHandler? DirtyChanged;

        void Load(string projectRoot);

        IReadOnlyList<string> Import(string refsRoot, string projectRoot);

        void Save();

        void MarkDirty();
    }
}
