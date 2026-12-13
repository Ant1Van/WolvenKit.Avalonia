using System.Collections.Generic;

namespace WolvenKit.App.Extensions;

public static class NodeViewModelExtensions
{
    public static void AddRange<T>(this ICollection<T> col, IEnumerable<T> items)
    {
        if (items is IList<T> itemsCol)
        {
            for (var i = 0; i < itemsCol.Count; i++)
            {
                col.Add(itemsCol[i]);
            }
        }
        else if (items is T[] itemsArr)
        {
            for (var i = 0; i < itemsArr.Length; i++)
            {
                col.Add(itemsArr[i]);
            }
        }
        else
        {
            foreach (var item in items)
            {
                col.Add(item);
            }
        }
    }
}
