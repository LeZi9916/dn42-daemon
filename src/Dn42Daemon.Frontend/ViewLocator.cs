using Avalonia.Controls;
using Avalonia.Controls.Templates;
using System;

namespace Dn42Daemon.Frontend
{
    public sealed class ViewLocator : IDataTemplate
    {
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

        public bool Match(object? data)
        {
            return data is not null &&
                   string.Equals(data.GetType().Namespace, "Dn42Daemon.Frontend.ViewModels", StringComparison.Ordinal) &&
                   data.GetType().Name.EndsWith("ViewModel", StringComparison.Ordinal);
        }
    }
}
