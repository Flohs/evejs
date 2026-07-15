using System.Collections.Generic;
using UnityEngine;

namespace EveJs.Movement.Unity
{
    /// <summary>
    /// Asset database of all configured ships. The Unity-side stand-in for the
    /// SDE type table the JS server reads movement dogma from. Manage it with the
    /// editor window under Tools/EVE/Ship Database.
    /// </summary>
    [CreateAssetMenu(fileName = "ShipDatabase", menuName = "EVE/Ship Database")]
    public class ShipDatabase : ScriptableObject
    {
        public List<ShipDefinition> ships = new List<ShipDefinition>();

        private Dictionary<int, ShipDefinition> _byTypeId;

        public ShipDefinition GetByTypeId(int typeId)
        {
            if (_byTypeId == null || _byTypeId.Count != ships.Count)
            {
                RebuildLookup();
            }
            return _byTypeId.TryGetValue(typeId, out ShipDefinition definition) ? definition : null;
        }

        public ShipDefinition GetByName(string displayName)
        {
            for (int i = 0; i < ships.Count; i++)
            {
                if (ships[i] != null && ships[i].displayName == displayName)
                {
                    return ships[i];
                }
            }
            return null;
        }

        private void RebuildLookup()
        {
            _byTypeId = new Dictionary<int, ShipDefinition>();
            for (int i = 0; i < ships.Count; i++)
            {
                if (ships[i] != null)
                {
                    _byTypeId[ships[i].typeId] = ships[i];
                }
            }
        }

        private void OnValidate()
        {
            _byTypeId = null;
        }
    }
}
