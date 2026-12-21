using System.Threading.Tasks;
using Content.Server.Engineering.Components;
using Content.Server.Stack;
using Content.Shared.Coordinates.Helpers;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Stacks;
using JetBrains.Annotations;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server.Engineering.EntitySystems
{
    [UsedImplicitly]
    public sealed partial class SpawnAfterInteractSystem : EntitySystem
    {
        [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
        [Dependency] private StackSystem _stackSystem = default!;
        [Dependency] private TurfSystem _turfSystem = default!;
        [Dependency] private SharedTransformSystem _transform = default!;
        [Dependency] private SharedMapSystem _maps = default!;

        public override void Initialize()
        {
            base.Initialize();

            SubscribeLocalEvent<SpawnAfterInteractComponent, AfterInteractEvent>(HandleAfterInteract);
            SubscribeLocalEvent<SpawnAfterInteractComponent, AfterInteractUsingEvent>(HandleAfterInteractUsing);
            SubscribeLocalEvent<SpawnAfterInteractComponent, InteractHandEvent>(HandleInteractHand);
            SubscribeLocalEvent<SpawnAfterInteractComponent, UseInHandEvent>(HandleUseInHand);
        }

        // Raised on the used entity: the packed item is held and the player clicked somewhere.
        private async void HandleAfterInteract(EntityUid uid, SpawnAfterInteractComponent component, AfterInteractEvent args)
        {
            if (args.Handled)
                return;

            if (await Deploy(uid, component, args.User, args.ClickLocation, args.CanReach))
                args.Handled = true;
        }

        // Raised on the target: the player clicked on the packed item while holding another item.
        private async void HandleAfterInteractUsing(EntityUid uid, SpawnAfterInteractComponent component, AfterInteractUsingEvent args)
        {
            if (args.Handled)
                return;

            if (await Deploy(uid, component, args.User, args.ClickLocation, args.CanReach))
                args.Handled = true;
        }

        // Raised on the target: the player clicked on the packed item with an empty hand.
        // This event carries no click location, so deploy where the item is lying.
        private async void HandleInteractHand(EntityUid uid, SpawnAfterInteractComponent component, InteractHandEvent args)
        {
            if (args.Handled)
                return;

            if (await DeployAtSelf(uid, component, args.User))
                args.Handled = true;
        }

        // Raised on the used entity: the player used the packed item in their hands
        // (e.g. clicked on its own sprite). Deploy where the item is held.
        private async void HandleUseInHand(EntityUid uid, SpawnAfterInteractComponent component, UseInHandEvent args)
        {
            if (args.Handled)
                return;

            if (await DeployAtSelf(uid, component, args.User))
                args.Handled = true;
        }

        private async Task<bool> DeployAtSelf(EntityUid uid, SpawnAfterInteractComponent component, EntityUid user)
        {
            var mapPos = _transform.ToMapCoordinates(Transform(uid).Coordinates);
            if (!_maps.TryFindGridAt(mapPos, out var gridUid, out _))
                return false;

            var coordinates = _transform.ToCoordinates(gridUid, mapPos);
            return await Deploy(uid, component, user, coordinates, canReach: true);
        }

        private async Task<bool> Deploy(EntityUid uid, SpawnAfterInteractComponent component, EntityUid user,
            EntityCoordinates clickLocation, bool canReach)
        {
            if (!canReach && !component.IgnoreDistance)
                return false;
            if (string.IsNullOrEmpty(component.Prototype))
                return false;
            var gridUid = _transform.GetGrid(clickLocation);
            if (!TryComp<MapGridComponent>(gridUid, out var grid))
                return false;
            if (!_maps.TryGetTileRef(gridUid.Value, grid, clickLocation, out var tileRef))
                return false;

            bool IsTileClear()
            {
                return tileRef.Tile.IsEmpty == false && !_turfSystem.IsTileBlocked(tileRef, CollisionGroup.MobMask);
            }

            if (!IsTileClear())
                return false;

            if (component.DoAfterTime > 0)
            {
                var doAfterArgs = new DoAfterArgs(EntityManager, user, component.DoAfterTime, new AwaitedDoAfterEvent(), null)
                {
                    BreakOnMove = true,
                };
                var result = await _doAfterSystem.WaitDoAfter(doAfterArgs);

                if (result != DoAfterStatus.Finished)
                    return false;
            }

            if (component.Deleted || !IsTileClear())
                return false;

            if (EntityManager.TryGetComponent(uid, out StackComponent? stackComp)
                && component.RemoveOnInteract && !_stackSystem.Use(uid, 1, stackComp))
            {
                return false;
            }

            EntityManager.SpawnEntity(component.Prototype, clickLocation.SnapToGrid(grid));

            if (component.RemoveOnInteract && stackComp == null)
                QueueDel(uid); // Frontier: TryQueueDel<QueueDel

            return true;
        }
    }
}
