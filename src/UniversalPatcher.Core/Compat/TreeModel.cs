using System.Collections;
using System.Collections.Generic;

// TreeParts.cs builds the Tuner's table tree out of these. Here they are a plain data model the
// new interface can show in its own tree control; lookups by key ignore case, as in Windows Forms.
namespace System.Windows.Forms
{
    public sealed class TreeNode
    {
        public TreeNode(string text)
        {
            Text = text;
            Name = "";
            Nodes = new TreeNodeCollection(this);
        }
        public string Text { get; set; }
        public string Name { get; set; }
        public object Tag { get; set; }
        public string ImageKey { get; set; }
        public string SelectedImageKey { get; set; }
        public TreeNode Parent { get; internal set; }
        public TreeNodeCollection Nodes { get; }
    }

    public sealed class TreeNodeCollection : IEnumerable<TreeNode>
    {
        private readonly TreeNode owner;
        private readonly List<TreeNode> items = new List<TreeNode>();

        public TreeNodeCollection(TreeNode owner = null) { this.owner = owner; }

        public int Count { get { return items.Count; } }
        public TreeNode this[int index] { get { return items[index]; } }
        public TreeNode this[string key] { get { return items.Find(n => Matches(n, key)); } }
        public bool ContainsKey(string key) { return this[key] != null; }

        public int Add(TreeNode node)
        {
            node.Parent = owner;
            items.Add(node);
            return items.Count - 1;
        }

        public void Clear()
        {
            foreach (TreeNode node in items)
                node.Parent = null;
            items.Clear();
        }

        private static bool Matches(TreeNode node, string key)
        {
            return !string.IsNullOrEmpty(key) && string.Equals(node.Name, key, StringComparison.OrdinalIgnoreCase);
        }

        public IEnumerator<TreeNode> GetEnumerator() { return items.GetEnumerator(); }
        IEnumerator IEnumerable.GetEnumerator() { return items.GetEnumerator(); }
    }

    /// <summary>Identifies a Tuner tab in the navigation history (TreeParts.Navi).</summary>
    public sealed class TabPage
    {
        public string Name { get; set; } = "";
        public string Text { get; set; } = "";
    }
}
