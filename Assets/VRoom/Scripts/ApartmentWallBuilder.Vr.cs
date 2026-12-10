using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The simplified VR version (Meta Quest 3): no windows, no mouse, no saved projects. The ready apartment 3A is built
    /// from the plan and the player walks through it; the walls stop the body like in the walking mode of the editor.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        /// <summary>True in the VR build: no IMGUI, no camera framing, no project files.</summary>
        public bool VrMode { get; set; }

        /// <summary>Where the player starts (the hall, by the entrance).</summary>
        public Vector3 VrSpawn { get; private set; }

        void StartVrDemo()
        {
            _projects.Add(new Project { name = "Квартира 3А" });
            _cur = 0;
            _page = Page.Editor;
            _camMode = CamMode.Walk;   // the ceiling and the glass above the parapets are shown; no walker is made, the headset moves the camera
            LoadPlanLayout();
            _undo.Clear();
            _redo.Clear();

            var spawn = new Vector2(8.2f, 1.4f);
            for (int i = 0; i < _rooms.Count; i++) if (KindOfRoom(_rooms[i].name) == RoomKind.Hall) { spawn = _rooms[i].point; break; }
            VrSpawn = new Vector3(spawn.x, 0f, spawn.y);
        }

        /// <summary>Keeps a body at this point of the floor out of the walls.</summary>
        public Vector2 VrResolve(Vector2 position) => ResolveWalls(position);

        /// <summary>Switches between the plain apartment and the technical networks laid out by the program.</summary>
        public bool VrToggleNetworks()
        {
            bool on = LayerView != 1;
            if (on) { SetLayerView(1); AutoInfrastructure(); }
            else SetLayerView(0);
            return on;
        }
    }
}
