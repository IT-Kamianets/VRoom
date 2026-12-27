using System.Collections.Generic;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The looks of the room doors. A door chosen in the catalog is shown in the doorway under the cursor at once, a click keeps it
    /// there, and the next doorway can be pointed at; Esc or the right button ends it. The look is a part of the opening, so it is
    /// saved with the plan, goes to the account and can be undone.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        const float DoorInset = 0.015f;     // a leaf with a frame hangs this far from the side of the opening

        DoorModels _doorModels;
        DoorModels TheDoorModels => _doorModels ??= new DoorModels();
        int _doorModelsSeen;

        string _doorPick;                   // the look that is being hung ("" is the plain door), null when none is
        DoorObj _doorTry;                   // the doorway that shows it now, before the click

        // ---------------------------------------------------------------- dressing a door

        // Makes what is seen of a door: its model, or the plain leaf (also while the model is on its way).
        void DressDoor(DoorObj d, string style)
        {
            UndressDoor(d);
            float length = d.spec.hi - d.spec.lo - 0.03f, height = d.spec.height;
            var cut = string.IsNullOrEmpty(style) || length < 0.3f || height < 0.5f ? null : TheDoorModels.Fit(style, length, height, d.spec.half);
            d.cut = cut;
            d.inset = cut != null ? DoorInset : 0f;
            d.look = new GameObject("Look");
            d.look.transform.SetParent(d.pivot, false);
            if (cut == null)
            {
                var box = new MeshBox();
                AddBox(box, Vector2.zero, new Vector2(0f, 1f), 0f, length, 0.02f, 0f, height);   // along the local z axis from the hinge
                var leaf = new GameObject("Leaf", typeof(MeshFilter), typeof(MeshRenderer));
                leaf.transform.SetParent(d.look.transform, false);
                leaf.GetComponent<MeshFilter>().sharedMesh = box.ToMesh("Door");
                leaf.GetComponent<MeshRenderer>().sharedMaterial = DoorPaint.Wood;
                DoorHandle.Add(d.look.transform, length, height);
            }
            else
            {
                cut.users++;
                d.frame = new GameObject("Door frame");
                d.frame.transform.SetParent(d.pivot.parent, false);
                foreach (var (part, mesh, materials) in cut.pieces)
                {
                    var go = new GameObject(part.ToString(), typeof(MeshFilter), typeof(MeshRenderer));
                    go.transform.SetParent(part == DoorModels.Part.Frame ? d.frame.transform : d.look.transform, false);
                    go.GetComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = go.GetComponent<MeshRenderer>();
                    renderer.sharedMaterials = materials;
                    if (materials.Length > 0 && materials[0] != null && materials[0].renderQueue >= 3000) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;   // glass
                }

                var at = DoorHinge(d.spec) + DoorLeafDir(d.spec.op, d.spec.dir, 0f) * d.inset;
                var along = DoorLeafDir(d.spec.op, d.spec.dir, 0f);
                d.frame.transform.localPosition = new Vector3(at.x, 0f, at.y);
                d.frame.transform.localRotation = Quaternion.LookRotation(new Vector3(along.x, 0f, along.y));
            }

            PoseDoor(d);
        }

        void UndressDoor(DoorObj d)
        {
            if (d.cut != null) d.cut.users--;
            d.cut = null;
            if (d.look != null) Destroy(d.look);
            if (d.frame != null) Destroy(d.frame);
            d.look = d.frame = null;
        }

        // A model has come: the doors that wait for it put it on, on both floors.
        void DressWaitingDoors()
        {
            if (_doorModels == null || _doorModelsSeen == _doorModels.Loaded) return;
            _doorModelsSeen = _doorModels.Loaded;

            void Dress()
            {
                foreach (var d in _doorObjs)
                {
                    string style = d == _doorTry ? _doorPick : d.spec.op.style;
                    if (d.cut == null && !string.IsNullOrEmpty(style)) DressDoor(d, style);
                }
            }

            Dress();
            OnOtherFloor(Dress);
        }

        // ---------------------------------------------------------------- hanging a door of the catalog

        /// <summary>A door of the catalog is chosen: it is shown in the doorway under the cursor, a click hangs it.</summary>
        public bool DoorPicking => _doorPick != null;
        public string DoorPickTitle => _doorPick != null ? DoorCatalog.TitleOf(_doorPick) : "";

        public void UiPickDoor(string style)
        {
            if (!Ready || _walls.Count == 0) { Fail("Спочатку побудуйте стіни квартири."); Version++; return; }
            EndCarry(false);
            SelectFurniture(null);
            TryDoor(null);
            _doorPick = style ?? "";
            if (_doorPick.Length > 0) TheDoorModels.Fit(_doorPick, 0.87f, 2.07f, 0.075f);   // it is ready when the cursor comes to a doorway
            _error = _doorObjs.Count == 0;
            _message = _error ? "На цьому поверсі ще немає дверей: поставте їх на сторінці стін, крок «Двері та вікна»."
                : "«" + DoorPickTitle + "»: клацніть на двері в квартирі. Esc — закінчити.";
            Version++;
        }

        public void UiEndDoorPick()
        {
            if (_doorPick == null) return;
            TryDoor(null);
            _doorPick = null;
            _error = false;
            _message = "Готово.";
            Version++;
        }

        /// <summary>Hangs the chosen door in every doorway of this floor.</summary>
        public void UiDoorEverywhere()
        {
            if (_doorPick == null || _doorObjs.Count == 0) return;
            PushUndo();
            foreach (var d in _doorObjs) KeepDoor(d);
            _doorTry = null;
            Save();
            _error = false;
            _message = "«" + DoorPickTitle + "»: на всіх дверях поверху (" + _doorObjs.Count + ").";
            Version++;
        }

        /// <summary>The look of the door that is selected on the plan, without the word "двері".</summary>
        public string SelectedDoorModel => OpeningValid() ? DoorCatalog.TitleOf(OpsOf(_selOpKind, _selOpWall)[_selOpIdx].style).Replace(DoorCatalog.Kind + " ", "") : "";

        // Shows the chosen door in this doorway only; the one that showed it before gets its own look back.
        void TryDoor(DoorObj d)
        {
            if (d == _doorTry) return;
            var before = _doorTry;
            _doorTry = d;
            if (before != null && _doorObjs.Contains(before)) DressDoor(before, before.spec.op.style);
            if (d != null) DressDoor(d, _doorPick);
        }

        void KeepDoor(DoorObj d)
        {
            var copy = (Opening[])OpsOf(d.spec.kind, d.spec.wall).Clone();
            copy[d.spec.idx].style = _doorPick;
            SetOps(d.spec.kind, d.spec.wall, copy);
            d.spec.op = copy[d.spec.idx];
            DressDoor(d, _doorPick);
        }

        void HangDoor(DoorObj d)
        {
            if ((d.spec.op.style ?? "") != _doorPick)
            {
                PushUndo();
                KeepDoor(d);
                Save();
            }

            _error = false;
            _message = "«" + DoorPickTitle + "» поставлено. Клацніть інші двері або натисніть Esc.";
            Version++;
        }

        // The mouse while a door is being hung. True when nothing else may use this event.
        bool DoorPickGUI(Camera cam, Event e, float s, bool overUi, bool typing, Ray ray)
        {
            if (_doorPick == null) return false;
            if (e.type == EventType.Repaint)
            {
                _hoverFurniture = null;
                RefreshFrames();
                TryDoor(overUi ? null : _plan2D ? DoorOnPlan(cam, e.mousePosition, s) : DoorAtRay(ray, true));
            }
            else if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape && !typing)
            {
                UiEndDoorPick();
                e.Use();
            }
            else if (e.type == EventType.MouseDown && !overUi)
            {
                if (e.button == 1 && _plan2D) { UiEndDoorPick(); e.Use(); }
                else if (e.button == 0)
                {
                    var d = _plan2D ? DoorOnPlan(cam, e.mousePosition, s) : DoorAtRay(ray, true);
                    if (d != null) { HangDoor(d); e.Use(); }
                    else if (_plan2D) e.Use();   // in 3D a drag past the doors moves the view
                }
            }

            return true;
        }

        // The door on the 2D plan near the mouse: its opening or its leaf.
        DoorObj DoorOnPlan(Camera cam, Vector2 mouse, float s)
        {
            DoorObj best = null;
            float bestD = 14f * s;
            foreach (var d in _doorObjs)
            {
                var hinge = DoorHinge(d.spec);
                float length = d.spec.hi - d.spec.lo;
                foreach (float angle in new[] { 0f, d.angle })
                {
                    float distance = DistanceToSegment(mouse, WorldToGui(cam, hinge), WorldToGui(cam, hinge + DoorLeafDir(d.spec.op, d.spec.dir, angle) * length));
                    if (distance < bestD) { bestD = distance; best = d; }
                }
            }

            return best;
        }
    }
}
