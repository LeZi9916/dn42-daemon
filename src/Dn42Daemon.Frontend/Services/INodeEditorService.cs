using Dn42Daemon.Frontend.ViewModels;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Defines the contract for node Editor Service operations.
    /// </summary>
    public interface INodeEditorService
    {
        /// <summary>
        /// Shows the async.
        /// </summary>
        /// <param name="viewModel">The view Model.</param>
        /// <returns>The resulting task&lt; Node Editor Result&gt;, or `null` when unavailable.</returns>
        Task<NodeEditorResult?> ShowAsync(NodeEditorViewModel viewModel);
    }
}
