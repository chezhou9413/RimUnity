using System;
using System.Text;

namespace RimUnity.Editor
{
    internal static class ExportErrorMessage
    {
        internal static string Format(Exception error, string assetPath)
        {
            var text = new StringBuilder();
            if (error is AggregateException aggregate && aggregate.InnerExceptions.Count > 0)
            {
                text.Append("导出失败");
                if (!string.IsNullOrEmpty(assetPath)) text.Append("：").Append(assetPath);
                AppendChildren(text, aggregate, 0);
            }
            else
            {
                AppendError(text, error, 0);
            }
            return text.ToString();
        }

        private static void AppendChildren(StringBuilder text, AggregateException aggregate, int depth)
        {
            for (int i = 0; i < aggregate.InnerExceptions.Count; i++)
            {
                text.AppendLine().Append(' ', depth * 2).Append(i + 1).Append(". ");
                AppendError(text, aggregate.InnerExceptions[i], depth + 1);
            }
        }

        private static void AppendError(StringBuilder text, Exception error, int depth)
        {
            // AggregateException.Message concatenates its children and omits wrapped causes.
            if (error is AggregateException aggregate && aggregate.InnerExceptions.Count > 0)
            {
                text.Append("多个错误");
                AppendChildren(text, aggregate, depth);
                return;
            }

            text.Append(error.Message);
            if (error.InnerException == null) return;

            text.AppendLine().Append(' ', (depth + 1) * 2).Append("原因：");
            AppendError(text, error.InnerException, depth + 1);
        }
    }
}
