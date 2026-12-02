using UnityEditor;

namespace Pucaci.Editor
{
    public static class CornPhysicsSetupUtility
    {
        [MenuItem("Pucaci/Environment/Setup Corn Plant Physics & Colliders")]
        public static void SetupCornPhysicsInGameplay()
        {
            CornFieldGenerator.GenerateCornFields();
        }
    }
}
