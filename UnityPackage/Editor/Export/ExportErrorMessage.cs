using System;
using System.Text;

namespace RimUnity.Editor
{
    //整理导出和清理阶段的异常，供预制体导出窗口显示。
    internal static class ExportErrorMessage
    {
        //单条错误直接显示，多条错误按资源路径和序号列出。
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

        //按异常出现的顺序逐条编号，缩进表示嵌套层级。
        private static void AppendChildren(StringBuilder text, AggregateException aggregate, int depth)
        {
            for (int i = 0; i < aggregate.InnerExceptions.Count; i++)
            {
                text.AppendLine().Append(' ', depth * 2).Append(i + 1).Append(". ");
                AppendError(text, aggregate.InnerExceptions[i], depth + 1);
            }
        }

        //沿异常链展开每一层的错误原因。
        private static void AppendError(StringBuilder text, Exception error, int depth)
        {
            //聚合异常的默认消息会拼接子项并遗漏内层原因。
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
