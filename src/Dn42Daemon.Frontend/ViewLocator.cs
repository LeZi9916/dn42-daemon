using Avalonia.Controls;
using Avalonia.Controls.Templates;
using System;

namespace Dn42Daemon.Frontend
{
    /// <summary>
    /// Represents view Locator.
    /// </summary>
    public sealed class ViewLocator : IDataTemplate
    {
        /// <summary>
        /// Builds the view that matches the supplied view model.
        /// </summary>
        /// <param name="param">The parameter supplied by the view.</param>
        /// <returns>The resulting control, or `null` when unavailable.</returns>
        public Control? Build(object? param)
        {
            if (param is null)
            {
                return null;
            }

            var viewModelType = param.GetType();
            var fullName = viewModelType.FullName;
            if (fullName is null)
            {
                return new TextBlock { Text = "无法解析视图模型类型。" };
            }

            var viewName = fullName
                .Replace(".ViewModels.", ".Views.", StringComparison.Ordinal)
                .Replace("ViewModel", "View", StringComparison.Ordinal);
            var viewType = viewModelType.Assembly.GetType(viewName, throwOnError: false);
            if (viewType is null || Activator.CreateInstance(viewType) is not Control control)
            {
                return new TextBlock { Text = "未找到视图：" + viewName };
            }

            return control;
        }

        /// <summary>
        /// Determines whether the supplied data is a supported view model.
        /// </summary>
        /// <param name="data">The data to process.</param>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        public bool Match(object? data)
        {
            return data is not null &&
                   string.Equals(data.GetType().Namespace, "Dn42Daemon.Frontend.ViewModels", StringComparison.Ordinal) &&
                   data.GetType().Name.EndsWith("ViewModel", StringComparison.Ordinal);
        }
    }
}
