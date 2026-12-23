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

        private Dictionary<string, FieldTurretResearchNodeDefinition> _byId;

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

        public FieldTurretResearchNodeDefinition Find(string node)
        {
            if (string.IsNullOrWhiteSpace(node)) return null;
            if (_byId == null)
            {
                var index = new Dictionary<string, FieldTurretResearchNodeDefinition>(_nodes.Length);
                foreach (var definition in _nodes)
                    if (definition == null || string.IsNullOrWhiteSpace(definition.Id) || !index.TryAdd(definition.Id, definition))
                        throw new InvalidOperationException("Missing or duplicate turret research ID.");
                _byId = index;
            }
            return _byId.TryGetValue(node, out var match) ? match : null;
        }

        private void OnValidate() => _byId = null;
    }
}
