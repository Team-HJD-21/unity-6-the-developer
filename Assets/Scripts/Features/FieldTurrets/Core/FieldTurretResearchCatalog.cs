using System;
using System.Collections.Generic;
using UnityEngine;

namespace TeamHJD.Game.FieldTurrets
{
    [CreateAssetMenu(menuName = "The Developer/Field Turrets/Research Catalog")]
    public sealed class FieldTurretResearchCatalog : ScriptableObject
    {
        private const string ResourcePath = "FieldTurretResearchCatalog";
        private static FieldTurretResearchCatalog _default;

        [SerializeField] private FieldTurretResearchNodeDefinition[] _nodes = Array.Empty<FieldTurretResearchNodeDefinition>();

        private Dictionary<FieldTurretResearchNode, FieldTurretResearchNodeDefinition> _byNode;

        public static FieldTurretResearchCatalog Default
        {
            get
            {
                if (_default == null) _default = Resources.Load<FieldTurretResearchCatalog>(ResourcePath);
                if (_default == null) throw new InvalidOperationException("The field turret research catalog is missing.");
                return _default;
            }
        }

        public IReadOnlyList<FieldTurretResearchNodeDefinition> Nodes => _nodes;

        public FieldTurretResearchNodeDefinition Find(FieldTurretResearchNode node)
        {
            if (_byNode == null)
            {
                _byNode = new Dictionary<FieldTurretResearchNode, FieldTurretResearchNodeDefinition>(_nodes.Length);
                foreach (var definition in _nodes)
                    if (definition != null) _byNode.Add(definition.Node, definition);
            }
            return _byNode.TryGetValue(node, out var match) ? match : null;
        }

        private void OnValidate() => _byNode = null;
    }
}
