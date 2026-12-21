using System;
using System.Collections.Generic;
using System.Linq;

namespace MinasokoLauncher.Services
{
    /// <summary>ドロップした位置 (相手の機能のどちら側に置くか / 中央なら入れ替え)</summary>
    public enum DockSide { Left, Right, Top, Bottom, Swap }

    /// <summary>
    /// 3 つの機能の配置ツリー (<see cref="LayoutNode"/>) を操作する。
    /// どの操作も「各機能がちょうど 1 回ずつ現れる」状態を保つ。
    /// </summary>
    public static class LayoutTree
    {
        public const string Fav = "fav", Tasks = "tasks", Mon = "mon";
        public static readonly string[] AllSections = { Fav, Tasks, Mon };

        public static LayoutNode Leaf(string id) => new LayoutNode { Section = id };

        public static LayoutNode Split(bool vertical, params (LayoutNode Node, double Weight)[] children) => new LayoutNode
        {
            Vertical = vertical,
            Children = children.Select(c => c.Node).ToList(),
            Weights = children.Select(c => c.Weight).ToList(),
        };

        /// <summary>
        /// 旧バージョンの自動レイアウトと同じ形の初期配置。
        /// row: 横 3 列 / split: 上にお気に入り・下にタスクとモニター / stack: 縦 3 段
        /// </summary>
        public static LayoutNode Preset(string mode, IList<double> savedWeights = null)
        {
            bool Ok(int n) => savedWeights != null && savedWeights.Count == n && savedWeights.All(w => w > 0 && !double.IsNaN(w));
            switch (mode)
            {
                case "split":
                {
                    var w = Ok(2) ? savedWeights : new[] { 1.1, 0.95 };
                    return Split(true,
                        (Leaf(Fav), 0.75),
                        (Split(false, (Leaf(Tasks), w[0]), (Leaf(Mon), w[1])), 1.25));
                }
                case "stack":
                    return Split(true, (Leaf(Fav), 0.8), (Leaf(Tasks), 1.2), (Leaf(Mon), 1.1));
                default:
                {
                    var w = Ok(3) ? savedWeights : new[] { 1.25, 1.1, 0.95 };
                    return Split(false, (Leaf(Fav), w[0]), (Leaf(Tasks), w[1]), (Leaf(Mon), w[2]));
                }
            }
        }

        /// <summary>保存されていたツリーが壊れていないか (機能がちょうど 1 回ずつ、比率の数が子と一致など)</summary>
        public static bool IsValid(LayoutNode root)
        {
            if (root == null) return false;
            var seen = new List<string>();
            if (!Check(root, seen)) return false;
            return seen.Count == AllSections.Length && AllSections.All(seen.Contains);
        }

        private static bool Check(LayoutNode n, List<string> seen)
        {
            if (n == null) return false;
            if (n.IsLeaf)
            {
                if (!AllSections.Contains(n.Section) || seen.Contains(n.Section)) return false;
                seen.Add(n.Section);
                return n.Children == null || n.Children.Count == 0;
            }
            if (n.Children == null || n.Children.Count < 2) return false;
            if (n.Weights == null || n.Weights.Count != n.Children.Count) return false;
            if (n.Weights.Any(w => !(w > 0) || double.IsInfinity(w))) return false;
            return n.Children.All(c => Check(c, seen));
        }

        public static LayoutNode Clone(LayoutNode n) => n.IsLeaf
            ? Leaf(n.Section)
            : new LayoutNode { Vertical = n.Vertical, Children = n.Children.Select(Clone).ToList(), Weights = n.Weights.ToList() };

        /// <summary>機能 src を target の side 側へ移動 (Swap なら位置を入れ替え)。新しいツリーを返す。</summary>
        public static LayoutNode Move(LayoutNode root, string src, string target, DockSide side)
        {
            if (src == target) return root;
            root = Clone(root);

            if (side == DockSide.Swap)
            {
                var a = FindLeaf(root, src);
                var b = FindLeaf(root, target);
                if (a == null || b == null) return root;
                (a.Section, b.Section) = (b.Section, a.Section);
                return root;
            }

            root = Normalize(RemoveLeaf(root, src));
            if (root == null) return Leaf(src);

            bool vertical = side == DockSide.Top || side == DockSide.Bottom;
            bool after = side == DockSide.Right || side == DockSide.Bottom;
            var moved = Leaf(src);

            if (root.IsLeaf)
            {
                return Normalize(after
                    ? Split(vertical, (root, 1), (moved, 1))
                    : Split(vertical, (moved, 1), (root, 1)));
            }

            var parent = FindParent(root, target, out int index);
            if (parent == null) return root;
            if (parent.Vertical == vertical)
            {
                // 同じ向きに並んでいる列に割り込む: 相手の幅 (高さ) を半分ずつ分け合う
                double half = parent.Weights[index] / 2;
                parent.Weights[index] = half;
                int at = after ? index + 1 : index;
                parent.Children.Insert(at, moved);
                parent.Weights.Insert(at, half);
            }
            else
            {
                // 向きが違うので、相手を「相手 + 移動した機能」の分割で置き換える
                var targetNode = parent.Children[index];
                parent.Children[index] = after
                    ? Split(vertical, (targetNode, 1), (moved, 1))
                    : Split(vertical, (moved, 1), (targetNode, 1));
            }
            return Normalize(root);
        }

        private static LayoutNode FindLeaf(LayoutNode n, string id)
        {
            if (n.IsLeaf) return n.Section == id ? n : null;
            foreach (var c in n.Children)
            {
                var f = FindLeaf(c, id);
                if (f != null) return f;
            }
            return null;
        }

        private static LayoutNode FindParent(LayoutNode n, string id, out int index)
        {
            index = -1;
            if (n.IsLeaf) return null;
            for (int i = 0; i < n.Children.Count; i++)
            {
                if (n.Children[i].IsLeaf && n.Children[i].Section == id) { index = i; return n; }
                var p = FindParent(n.Children[i], id, out index);
                if (p != null) return p;
            }
            return null;
        }

        private static LayoutNode RemoveLeaf(LayoutNode n, string id)
        {
            if (n.IsLeaf) return n.Section == id ? null : n;
            for (int i = n.Children.Count - 1; i >= 0; i--)
            {
                var c = RemoveLeaf(n.Children[i], id);
                if (c == null) { n.Children.RemoveAt(i); n.Weights.RemoveAt(i); }
                else n.Children[i] = c;
            }
            return n.Children.Count == 0 ? null : n.Children.Count == 1 ? n.Children[0] : n;
        }

        /// <summary>子が 1 つだけの分割をなくし、同じ向きの入れ子を 1 段にまとめる</summary>
        public static LayoutNode Normalize(LayoutNode n)
        {
            if (n == null || n.IsLeaf) return n;
            var children = new List<LayoutNode>();
            var weights = new List<double>();
            for (int i = 0; i < n.Children.Count; i++)
            {
                var c = Normalize(n.Children[i]);
                if (c == null) continue;
                double w = n.Weights[i];
                if (!c.IsLeaf && c.Vertical == n.Vertical)
                {
                    double sum = c.Weights.Sum();
                    for (int j = 0; j < c.Children.Count; j++)
                    {
                        children.Add(c.Children[j]);
                        weights.Add(sum > 0 ? w * c.Weights[j] / sum : w / c.Children.Count);
                    }
                }
                else
                {
                    children.Add(c);
                    weights.Add(w);
                }
            }
            if (children.Count == 0) return null;
            if (children.Count == 1) return children[0];
            n.Children = children;
            n.Weights = weights;
            return n;
        }

        /// <summary>この部分木に、表示中の機能が 1 つでも含まれるか</summary>
        public static bool HasVisible(LayoutNode n, Func<string, bool> isVisible) =>
            n.IsLeaf ? isVisible(n.Section) : n.Children.Any(c => HasVisible(c, isVisible));
    }
}
