using LightProto;
using System;
using MemoryPack;
using System.Collections.Generic;
using Fantasy;
using Fantasy.Pool;
using Fantasy.Network.Interface;
using Fantasy.Serialize;

#pragma warning disable CS8625 // Cannot convert null literal to non-nullable reference type.
#pragma warning disable CS8618
#pragma warning disable CS8601 // Possible null reference assignment in generated message copies.
// ReSharper disable InconsistentNaming
// ReSharper disable CollectionNeverUpdated.Global
// ReSharper disable RedundantTypeArgumentsOfMethod
// ReSharper disable PartialTypeWithSinglePart
// ReSharper disable UnusedAutoPropertyAccessor.Global
// ReSharper disable PreferConcreteValueOverDefault
// ReSharper disable RedundantNameQualifier
// ReSharper disable MemberCanBePrivate.Global
// ReSharper disable CheckNamespace
// ReSharper disable FieldCanBeMadeReadOnly.Global
// ReSharper disable RedundantUsingDirective
// ReSharper disable ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
namespace Fantasy
{
    [Serializable]
    [ProtoContract]
    public partial class BattleFrameInput : AMessage, IDisposable
    {
        public static BattleFrameInput Create(bool autoReturn = true)
        {
            var battleFrameInput = MessageObjectPool<BattleFrameInput>.Rent();
            battleFrameInput.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                battleFrameInput.SetIsPool(false);
            }
            
            return battleFrameInput;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            MoveX = default;
            MoveY = default;
            AimX = default;
            AimY = default;
            Fire = default;
            UsePickupPressed = default;
            MessageObjectPool<BattleFrameInput>.Return(this);
        }

        public void CopyTo(ref BattleFrameInput other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.MoveX = MoveX;
            other.MoveY = MoveY;
            other.AimX = AimX;
            other.AimY = AimY;
            other.Fire = Fire;
            other.UsePickupPressed = UsePickupPressed;

        }

        public BattleFrameInput DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        [ProtoMember(1)]
        public int MoveX { get; set; }
        [ProtoMember(2)]
        public int MoveY { get; set; }
        [ProtoMember(3)]
        public int AimX { get; set; }
        [ProtoMember(4)]
        public int AimY { get; set; }
        [ProtoMember(5)]
        public uint Fire { get; set; }
        [ProtoMember(6)]
        public bool UsePickupPressed { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class C2B_BattleInput : AMessage, ICustomRouteMessage
    {
        public static C2B_BattleInput Create(bool autoReturn = true)
        {
            var c2B_BattleInput = MessageObjectPool<C2B_BattleInput>.Rent();
            c2B_BattleInput.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2B_BattleInput.SetIsPool(false);
            }
            
            return c2B_BattleInput;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            MatchId = default;
            if (Input != null)
            {
                Input.Dispose();
                Input = null;
            }
            MessageObjectPool<C2B_BattleInput>.Return(this);
        }

        public void CopyTo(ref C2B_BattleInput other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.MatchId = MatchId;
            other.Input = Input?.DeepCopy();

        }

        public C2B_BattleInput DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2B_BattleInput; } 
        [ProtoIgnore]
        public int RouteType => Fantasy.RouteType.BattleInputRoute;
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(4)]
        public BattleFrameInput Input { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class BattlePresentationEvent : AMessage, IDisposable
    {
        public static BattlePresentationEvent Create(bool autoReturn = true)
        {
            var battlePresentationEvent = MessageObjectPool<BattlePresentationEvent>.Rent();
            battlePresentationEvent.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                battlePresentationEvent.SetIsPool(false);
            }
            
            return battlePresentationEvent;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            Kind = default;
            Seat = default;
            TargetSeat = default;
            ObjectId = default;
            PointId = default;
            Pickup = default;
            Amount = default;
            Health = default;
            UpperScore = default;
            LowerScore = default;
            Outcome = default;
            MessageObjectPool<BattlePresentationEvent>.Return(this);
        }

        public void CopyTo(ref BattlePresentationEvent other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.Kind = Kind;
            other.Seat = Seat;
            other.TargetSeat = TargetSeat;
            other.ObjectId = ObjectId;
            other.PointId = PointId;
            other.Pickup = Pickup;
            other.Amount = Amount;
            other.Health = Health;
            other.UpperScore = UpperScore;
            other.LowerScore = LowerScore;
            other.Outcome = Outcome;

        }

        public BattlePresentationEvent DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        [ProtoMember(1)]
        public uint Kind { get; set; }
        [ProtoMember(2)]
        public uint Seat { get; set; }
        [ProtoMember(3)]
        public uint TargetSeat { get; set; }
        [ProtoMember(4)]
        public uint ObjectId { get; set; }
        [ProtoMember(5)]
        public uint PointId { get; set; }
        [ProtoMember(6)]
        public uint Pickup { get; set; }
        [ProtoMember(7)]
        public int Amount { get; set; }
        [ProtoMember(8)]
        public int Health { get; set; }
        [ProtoMember(9)]
        public uint UpperScore { get; set; }
        [ProtoMember(10)]
        public uint LowerScore { get; set; }
        [ProtoMember(11)]
        public uint Outcome { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class BattleFramePlayerState : AMessage, IDisposable
    {
        public static BattleFramePlayerState Create(bool autoReturn = true)
        {
            var battleFramePlayerState = MessageObjectPool<BattleFramePlayerState>.Rent();
            battleFramePlayerState.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                battleFramePlayerState.SetIsPool(false);
            }
            
            return battleFramePlayerState;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            PositionX = default;
            PositionY = default;
            FacingX = default;
            FacingY = default;
            Health = default;
            RespawnFrame = default;
            HeldPickup = default;
            MessageObjectPool<BattleFramePlayerState>.Return(this);
        }

        public void CopyTo(ref BattleFramePlayerState other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.PositionX = PositionX;
            other.PositionY = PositionY;
            other.FacingX = FacingX;
            other.FacingY = FacingY;
            other.Health = Health;
            other.RespawnFrame = RespawnFrame;
            other.HeldPickup = HeldPickup;

        }

        public BattleFramePlayerState DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        [ProtoMember(1)]
        public long PositionX { get; set; }
        [ProtoMember(2)]
        public long PositionY { get; set; }
        [ProtoMember(3)]
        public long FacingX { get; set; }
        [ProtoMember(4)]
        public long FacingY { get; set; }
        [ProtoMember(5)]
        public uint Health { get; set; }
        [ProtoMember(6)]
        public int RespawnFrame { get; set; }
        [ProtoMember(7)]
        public uint HeldPickup { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class BattleFrameBulletState : AMessage, IDisposable
    {
        public static BattleFrameBulletState Create(bool autoReturn = true)
        {
            var battleFrameBulletState = MessageObjectPool<BattleFrameBulletState>.Rent();
            battleFrameBulletState.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                battleFrameBulletState.SetIsPool(false);
            }
            
            return battleFrameBulletState;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            Id = default;
            PositionX = default;
            PositionY = default;
            MessageObjectPool<BattleFrameBulletState>.Return(this);
        }

        public void CopyTo(ref BattleFrameBulletState other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.Id = Id;
            other.PositionX = PositionX;
            other.PositionY = PositionY;

        }

        public BattleFrameBulletState DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        [ProtoMember(1)]
        public uint Id { get; set; }
        [ProtoMember(2)]
        public long PositionX { get; set; }
        [ProtoMember(3)]
        public long PositionY { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class BattleFramePickupState : AMessage, IDisposable
    {
        public static BattleFramePickupState Create(bool autoReturn = true)
        {
            var battleFramePickupState = MessageObjectPool<BattleFramePickupState>.Rent();
            battleFramePickupState.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                battleFramePickupState.SetIsPool(false);
            }
            
            return battleFramePickupState;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            Id = default;
            Kind = default;
            PositionX = default;
            PositionY = default;
            MessageObjectPool<BattleFramePickupState>.Return(this);
        }

        public void CopyTo(ref BattleFramePickupState other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.Id = Id;
            other.Kind = Kind;
            other.PositionX = PositionX;
            other.PositionY = PositionY;

        }

        public BattleFramePickupState DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        [ProtoMember(1)]
        public uint Id { get; set; }
        [ProtoMember(2)]
        public uint Kind { get; set; }
        [ProtoMember(3)]
        public long PositionX { get; set; }
        [ProtoMember(4)]
        public long PositionY { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class BattleFrameState : AMessage, IDisposable
    {
        public static BattleFrameState Create(bool autoReturn = true)
        {
            var battleFrameState = MessageObjectPool<BattleFrameState>.Rent();
            battleFrameState.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                battleFrameState.SetIsPool(false);
            }
            
            return battleFrameState;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            MatchId = default;
            CompletedFrame = default;
            StartAtMs = default;
            EndAtMs = default;
            Phase = default;
            Outcome = default;
            RosterMask = default;
            RetiredMask = default;
            UpperScore = default;
            LowerScore = default;
            MaxHealth = default;
            foreach (var __t in Players) __t.Dispose();
            Players.Clear();
            foreach (var __t in Bullets) __t.Dispose();
            Bullets.Clear();
            foreach (var __t in Pickups) __t.Dispose();
            Pickups.Clear();
            SceneKey = default;
            MessageObjectPool<BattleFrameState>.Return(this);
        }

        public void CopyTo(ref BattleFrameState other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.MatchId = MatchId;
            other.CompletedFrame = CompletedFrame;
            other.StartAtMs = StartAtMs;
            other.EndAtMs = EndAtMs;
            other.Phase = Phase;
            other.Outcome = Outcome;
            other.RosterMask = RosterMask;
            other.RetiredMask = RetiredMask;
            other.UpperScore = UpperScore;
            other.LowerScore = LowerScore;
            other.MaxHealth = MaxHealth;
            other.Players = new List<BattleFramePlayerState>(Players.Count);
            foreach (var __item in Players) other.Players.Add(__item.DeepCopy());
            other.Bullets = new List<BattleFrameBulletState>(Bullets.Count);
            foreach (var __item in Bullets) other.Bullets.Add(__item.DeepCopy());
            other.Pickups = new List<BattleFramePickupState>(Pickups.Count);
            foreach (var __item in Pickups) other.Pickups.Add(__item.DeepCopy());
            other.SceneKey = SceneKey;

        }

        public BattleFrameState DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public int CompletedFrame { get; set; }
        [ProtoMember(5)]
        public long StartAtMs { get; set; }
        [ProtoMember(6)]
        public long EndAtMs { get; set; }
        [ProtoMember(7)]
        public uint Phase { get; set; }
        [ProtoMember(8)]
        public uint Outcome { get; set; }
        [ProtoMember(9)]
        public uint RosterMask { get; set; }
        [ProtoMember(10)]
        public uint RetiredMask { get; set; }
        [ProtoMember(11)]
        public uint UpperScore { get; set; }
        [ProtoMember(12)]
        public uint LowerScore { get; set; }
        [ProtoMember(13)]
        public uint MaxHealth { get; set; }
        /// <summary>
        /// One entry per seat in seat order, including empty seats.
        /// </summary>
        [ProtoMember(14)]
        public List<BattleFramePlayerState> Players { get; set; } = new List<BattleFramePlayerState>();
        [ProtoMember(15)]
        public List<BattleFrameBulletState> Bullets { get; set; } = new List<BattleFrameBulletState>();
        [ProtoMember(16)]
        public List<BattleFramePickupState> Pickups { get; set; } = new List<BattleFramePickupState>();
        [ProtoMember(17)]
        public string SceneKey { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class B2C_BattleFrame : AMessage, ICustomRouteMessage
    {
        public static B2C_BattleFrame Create(bool autoReturn = true)
        {
            var b2C_BattleFrame = MessageObjectPool<B2C_BattleFrame>.Rent();
            b2C_BattleFrame.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                b2C_BattleFrame.SetIsPool(false);
            }
            
            return b2C_BattleFrame;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            foreach (var __t in Events) __t.Dispose();
            Events.Clear();
            if (State != null)
            {
                State.Dispose();
                State = null;
            }
            MessageObjectPool<B2C_BattleFrame>.Return(this);
        }

        public void CopyTo(ref B2C_BattleFrame other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.Events = new List<BattlePresentationEvent>(Events.Count);
            foreach (var __item in Events) other.Events.Add(__item.DeepCopy());
            other.State = State?.DeepCopy();

        }

        public B2C_BattleFrame DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.B2C_BattleFrame; } 
        [ProtoIgnore]
        public int RouteType => Fantasy.RouteType.BattleInputRoute;
        [ProtoMember(7)]
        public List<BattlePresentationEvent> Events { get; set; } = new List<BattlePresentationEvent>();
        [ProtoMember(8)]
        public BattleFrameState State { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class C2G_ResumeBattleRequest : AMessage, IRequest
    {
        public static C2G_ResumeBattleRequest Create(bool autoReturn = true)
        {
            var c2G_ResumeBattleRequest = MessageObjectPool<C2G_ResumeBattleRequest>.Rent();
            c2G_ResumeBattleRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2G_ResumeBattleRequest.SetIsPool(false);
            }
            
            return c2G_ResumeBattleRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            MatchId = default;
            RequestId = default;
            MessageObjectPool<C2G_ResumeBattleRequest>.Return(this);
        }

        public void CopyTo(ref C2G_ResumeBattleRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.MatchId = MatchId;
            other.RequestId = RequestId;

        }

        public C2G_ResumeBattleRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_ResumeBattleRequest; } 
        [ProtoIgnore]
        public G2C_ResumeBattleResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public ulong RequestId { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_ResumeBattleResponse : AMessage, IResponse
    {
        public static G2C_ResumeBattleResponse Create(bool autoReturn = true)
        {
            var g2C_ResumeBattleResponse = MessageObjectPool<G2C_ResumeBattleResponse>.Rent();
            g2C_ResumeBattleResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_ResumeBattleResponse.SetIsPool(false);
            }
            
            return g2C_ResumeBattleResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            MatchId = default;
            RequestId = default;
            MessageObjectPool<G2C_ResumeBattleResponse>.Return(this);
        }

        public void CopyTo(ref G2C_ResumeBattleResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.MatchId = MatchId;
            other.RequestId = RequestId;

        }

        public G2C_ResumeBattleResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_ResumeBattleResponse; } 
        [ProtoMember(3)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public ulong RequestId { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class RoomMemberView : AMessage, IDisposable
    {
        public static RoomMemberView Create(bool autoReturn = true)
        {
            var roomMemberView = MessageObjectPool<RoomMemberView>.Rent();
            roomMemberView.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                roomMemberView.SetIsPool(false);
            }
            
            return roomMemberView;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            PlayerId = default;
            AccountName = default;
            Seat = default;
            Ready = default;
            JoinOrder = default;
            PendingSettlementMatchId = default;
            MessageObjectPool<RoomMemberView>.Return(this);
        }

        public void CopyTo(ref RoomMemberView other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.PlayerId = PlayerId;
            other.AccountName = AccountName;
            other.Seat = Seat;
            other.Ready = Ready;
            other.JoinOrder = JoinOrder;
            other.PendingSettlementMatchId = PendingSettlementMatchId;

        }

        public RoomMemberView DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        [ProtoMember(1)]
        public long PlayerId { get; set; }
        [ProtoMember(2)]
        public string AccountName { get; set; }
        [ProtoMember(3)]
        public int Seat { get; set; }
        [ProtoMember(4)]
        public bool Ready { get; set; }
        [ProtoMember(5)]
        public uint JoinOrder { get; set; }
        [ProtoMember(6)]
        public long PendingSettlementMatchId { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class RoomView : AMessage, IDisposable
    {
        public static RoomView Create(bool autoReturn = true)
        {
            var roomView = MessageObjectPool<RoomView>.Rent();
            roomView.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                roomView.SetIsPool(false);
            }
            
            return roomView;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            RoomId = default;
            RoomNo = default;
            Revision = default;
            Phase = default;
            HostPlayerId = default;
            ActiveMatchId = default;
            SeatOwners.Clear();
            foreach (var __t in Members) __t.Dispose();
            Members.Clear();
            MessageObjectPool<RoomView>.Return(this);
        }

        public void CopyTo(ref RoomView other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.RoomId = RoomId;
            other.RoomNo = RoomNo;
            other.Revision = Revision;
            other.Phase = Phase;
            other.HostPlayerId = HostPlayerId;
            other.ActiveMatchId = ActiveMatchId;
            other.SeatOwners = new List<long>(SeatOwners);
            other.Members = new List<RoomMemberView>(Members.Count);
            foreach (var __item in Members) other.Members.Add(__item.DeepCopy());

        }

        public RoomView DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        [ProtoMember(1)]
        public long RoomId { get; set; }
        [ProtoMember(2)]
        public int RoomNo { get; set; }
        [ProtoMember(3)]
        public ulong Revision { get; set; }
        [ProtoMember(4)]
        public uint Phase { get; set; }
        [ProtoMember(5)]
        public long HostPlayerId { get; set; }
        [ProtoMember(6)]
        public long ActiveMatchId { get; set; }
        [ProtoMember(7)]
        public List<long> SeatOwners { get; set; } = new List<long>();
        [ProtoMember(8)]
        public List<RoomMemberView> Members { get; set; } = new List<RoomMemberView>();
    }
    [Serializable]
    [ProtoContract]
    public partial class SettlementView : AMessage, IDisposable
    {
        public static SettlementView Create(bool autoReturn = true)
        {
            var settlementView = MessageObjectPool<SettlementView>.Rent();
            settlementView.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                settlementView.SetIsPool(false);
            }
            
            return settlementView;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            RoomId = default;
            MatchId = default;
            UpperScore = default;
            LowerScore = default;
            PlayerOutcome = default;
            RewardCoins = default;
            Balance = default;
            MessageObjectPool<SettlementView>.Return(this);
        }

        public void CopyTo(ref SettlementView other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.RoomId = RoomId;
            other.MatchId = MatchId;
            other.UpperScore = UpperScore;
            other.LowerScore = LowerScore;
            other.PlayerOutcome = PlayerOutcome;
            other.RewardCoins = RewardCoins;
            other.Balance = Balance;

        }

        public SettlementView DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        [ProtoMember(1)]
        public long RoomId { get; set; }
        [ProtoMember(2)]
        public long MatchId { get; set; }
        [ProtoMember(4)]
        public uint UpperScore { get; set; }
        [ProtoMember(5)]
        public uint LowerScore { get; set; }
        [ProtoMember(6)]
        public uint PlayerOutcome { get; set; }
        [ProtoMember(7)]
        public int RewardCoins { get; set; }
        [ProtoMember(8)]
        public long Balance { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class C2G_LoginRequest : AMessage, IRequest
    {
        public static C2G_LoginRequest Create(bool autoReturn = true)
        {
            var c2G_LoginRequest = MessageObjectPool<C2G_LoginRequest>.Rent();
            c2G_LoginRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2G_LoginRequest.SetIsPool(false);
            }
            
            return c2G_LoginRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            AccountName = default;
            MessageObjectPool<C2G_LoginRequest>.Return(this);
        }

        public void CopyTo(ref C2G_LoginRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.AccountName = AccountName;

        }

        public C2G_LoginRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_LoginRequest; } 
        [ProtoIgnore]
        public G2C_LoginResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public string AccountName { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_LoginResponse : AMessage, IResponse
    {
        public static G2C_LoginResponse Create(bool autoReturn = true)
        {
            var g2C_LoginResponse = MessageObjectPool<G2C_LoginResponse>.Rent();
            g2C_LoginResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_LoginResponse.SetIsPool(false);
            }
            
            return g2C_LoginResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            PlayerId = default;
            Balance = default;
            EntryPage = default;
            if (Room != null)
            {
                Room.Dispose();
                Room = null;
            }
            if (Settlement != null)
            {
                Settlement.Dispose();
                Settlement = null;
            }
            ErrorCode = default;
            MessageObjectPool<G2C_LoginResponse>.Return(this);
        }

        public void CopyTo(ref G2C_LoginResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.PlayerId = PlayerId;
            other.Balance = Balance;
            other.EntryPage = EntryPage;
            other.Room = Room?.DeepCopy();
            other.Settlement = Settlement?.DeepCopy();
            other.ErrorCode = ErrorCode;

        }

        public G2C_LoginResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_LoginResponse; } 
        [ProtoMember(1)]
        public long PlayerId { get; set; }
        [ProtoMember(2)]
        public long Balance { get; set; }
        [ProtoMember(3)]
        public uint EntryPage { get; set; }
        [ProtoMember(4)]
        public RoomView Room { get; set; }
        [ProtoMember(5)]
        public SettlementView Settlement { get; set; }
        [ProtoMember(7)]
        public uint ErrorCode { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class C2G_CreateRoomRequest : AMessage, IRequest
    {
        public static C2G_CreateRoomRequest Create(bool autoReturn = true)
        {
            var c2G_CreateRoomRequest = MessageObjectPool<C2G_CreateRoomRequest>.Rent();
            c2G_CreateRoomRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2G_CreateRoomRequest.SetIsPool(false);
            }
            
            return c2G_CreateRoomRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            RequestId = default;
            MessageObjectPool<C2G_CreateRoomRequest>.Return(this);
        }

        public void CopyTo(ref C2G_CreateRoomRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.RequestId = RequestId;

        }

        public C2G_CreateRoomRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_CreateRoomRequest; } 
        [ProtoIgnore]
        public G2C_CreateRoomResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public ulong RequestId { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_CreateRoomResponse : AMessage, IResponse
    {
        public static G2C_CreateRoomResponse Create(bool autoReturn = true)
        {
            var g2C_CreateRoomResponse = MessageObjectPool<G2C_CreateRoomResponse>.Rent();
            g2C_CreateRoomResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_CreateRoomResponse.SetIsPool(false);
            }
            
            return g2C_CreateRoomResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            if (Room != null)
            {
                Room.Dispose();
                Room = null;
            }
            MessageObjectPool<G2C_CreateRoomResponse>.Return(this);
        }

        public void CopyTo(ref G2C_CreateRoomResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.Room = Room?.DeepCopy();

        }

        public G2C_CreateRoomResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_CreateRoomResponse; } 
        [ProtoMember(2)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public RoomView Room { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class C2G_JoinRoomRequest : AMessage, IRequest
    {
        public static C2G_JoinRoomRequest Create(bool autoReturn = true)
        {
            var c2G_JoinRoomRequest = MessageObjectPool<C2G_JoinRoomRequest>.Rent();
            c2G_JoinRoomRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2G_JoinRoomRequest.SetIsPool(false);
            }
            
            return c2G_JoinRoomRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            RequestId = default;
            RoomNo = default;
            MessageObjectPool<C2G_JoinRoomRequest>.Return(this);
        }

        public void CopyTo(ref C2G_JoinRoomRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.RequestId = RequestId;
            other.RoomNo = RoomNo;

        }

        public C2G_JoinRoomRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_JoinRoomRequest; } 
        [ProtoIgnore]
        public G2C_JoinRoomResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public ulong RequestId { get; set; }
        [ProtoMember(2)]
        public int RoomNo { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_JoinRoomResponse : AMessage, IResponse
    {
        public static G2C_JoinRoomResponse Create(bool autoReturn = true)
        {
            var g2C_JoinRoomResponse = MessageObjectPool<G2C_JoinRoomResponse>.Rent();
            g2C_JoinRoomResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_JoinRoomResponse.SetIsPool(false);
            }
            
            return g2C_JoinRoomResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            if (Room != null)
            {
                Room.Dispose();
                Room = null;
            }
            MessageObjectPool<G2C_JoinRoomResponse>.Return(this);
        }

        public void CopyTo(ref G2C_JoinRoomResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.Room = Room?.DeepCopy();

        }

        public G2C_JoinRoomResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_JoinRoomResponse; } 
        [ProtoMember(2)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public RoomView Room { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class C2G_SelectSeatRequest : AMessage, IRequest
    {
        public static C2G_SelectSeatRequest Create(bool autoReturn = true)
        {
            var c2G_SelectSeatRequest = MessageObjectPool<C2G_SelectSeatRequest>.Rent();
            c2G_SelectSeatRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2G_SelectSeatRequest.SetIsPool(false);
            }
            
            return c2G_SelectSeatRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            RoomId = default;
            RequestId = default;
            Seat = default;
            JoinOrder = default;
            ExpectedRevision = default;
            MessageObjectPool<C2G_SelectSeatRequest>.Return(this);
        }

        public void CopyTo(ref C2G_SelectSeatRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.RoomId = RoomId;
            other.RequestId = RequestId;
            other.Seat = Seat;
            other.JoinOrder = JoinOrder;
            other.ExpectedRevision = ExpectedRevision;

        }

        public C2G_SelectSeatRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_SelectSeatRequest; } 
        [ProtoIgnore]
        public G2C_SelectSeatResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public long RoomId { get; set; }
        [ProtoMember(2)]
        public ulong RequestId { get; set; }
        [ProtoMember(3)]
        public int Seat { get; set; }
        [ProtoMember(4)]
        public uint JoinOrder { get; set; }
        [ProtoMember(5)]
        public ulong ExpectedRevision { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_SelectSeatResponse : AMessage, IResponse
    {
        public static G2C_SelectSeatResponse Create(bool autoReturn = true)
        {
            var g2C_SelectSeatResponse = MessageObjectPool<G2C_SelectSeatResponse>.Rent();
            g2C_SelectSeatResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_SelectSeatResponse.SetIsPool(false);
            }
            
            return g2C_SelectSeatResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            if (Room != null)
            {
                Room.Dispose();
                Room = null;
            }
            MessageObjectPool<G2C_SelectSeatResponse>.Return(this);
        }

        public void CopyTo(ref G2C_SelectSeatResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.Room = Room?.DeepCopy();

        }

        public G2C_SelectSeatResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_SelectSeatResponse; } 
        [ProtoMember(2)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public RoomView Room { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class C2G_SetReadyRequest : AMessage, IRequest
    {
        public static C2G_SetReadyRequest Create(bool autoReturn = true)
        {
            var c2G_SetReadyRequest = MessageObjectPool<C2G_SetReadyRequest>.Rent();
            c2G_SetReadyRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2G_SetReadyRequest.SetIsPool(false);
            }
            
            return c2G_SetReadyRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            RoomId = default;
            RequestId = default;
            Ready = default;
            JoinOrder = default;
            ExpectedRevision = default;
            MessageObjectPool<C2G_SetReadyRequest>.Return(this);
        }

        public void CopyTo(ref C2G_SetReadyRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.RoomId = RoomId;
            other.RequestId = RequestId;
            other.Ready = Ready;
            other.JoinOrder = JoinOrder;
            other.ExpectedRevision = ExpectedRevision;

        }

        public C2G_SetReadyRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_SetReadyRequest; } 
        [ProtoIgnore]
        public G2C_SetReadyResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public long RoomId { get; set; }
        [ProtoMember(2)]
        public ulong RequestId { get; set; }
        [ProtoMember(3)]
        public bool Ready { get; set; }
        [ProtoMember(4)]
        public uint JoinOrder { get; set; }
        [ProtoMember(5)]
        public ulong ExpectedRevision { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_SetReadyResponse : AMessage, IResponse
    {
        public static G2C_SetReadyResponse Create(bool autoReturn = true)
        {
            var g2C_SetReadyResponse = MessageObjectPool<G2C_SetReadyResponse>.Rent();
            g2C_SetReadyResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_SetReadyResponse.SetIsPool(false);
            }
            
            return g2C_SetReadyResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            if (Room != null)
            {
                Room.Dispose();
                Room = null;
            }
            MessageObjectPool<G2C_SetReadyResponse>.Return(this);
        }

        public void CopyTo(ref G2C_SetReadyResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.Room = Room?.DeepCopy();

        }

        public G2C_SetReadyResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_SetReadyResponse; } 
        [ProtoMember(2)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public RoomView Room { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class C2G_StartMatchRequest : AMessage, IRequest
    {
        public static C2G_StartMatchRequest Create(bool autoReturn = true)
        {
            var c2G_StartMatchRequest = MessageObjectPool<C2G_StartMatchRequest>.Rent();
            c2G_StartMatchRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2G_StartMatchRequest.SetIsPool(false);
            }
            
            return c2G_StartMatchRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            RoomId = default;
            RequestId = default;
            ExpectedRevision = default;
            MessageObjectPool<C2G_StartMatchRequest>.Return(this);
        }

        public void CopyTo(ref C2G_StartMatchRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.RoomId = RoomId;
            other.RequestId = RequestId;
            other.ExpectedRevision = ExpectedRevision;

        }

        public C2G_StartMatchRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_StartMatchRequest; } 
        [ProtoIgnore]
        public G2C_StartMatchResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public long RoomId { get; set; }
        [ProtoMember(2)]
        public ulong RequestId { get; set; }
        [ProtoMember(3)]
        public ulong ExpectedRevision { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_StartMatchResponse : AMessage, IResponse
    {
        public static G2C_StartMatchResponse Create(bool autoReturn = true)
        {
            var g2C_StartMatchResponse = MessageObjectPool<G2C_StartMatchResponse>.Rent();
            g2C_StartMatchResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_StartMatchResponse.SetIsPool(false);
            }
            
            return g2C_StartMatchResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            MatchId = default;
            RoomRevision = default;
            StartStatus = default;
            MessageObjectPool<G2C_StartMatchResponse>.Return(this);
        }

        public void CopyTo(ref G2C_StartMatchResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.MatchId = MatchId;
            other.RoomRevision = RoomRevision;
            other.StartStatus = StartStatus;

        }

        public G2C_StartMatchResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_StartMatchResponse; } 
        [ProtoMember(4)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public ulong RoomRevision { get; set; }
        [ProtoMember(3)]
        public uint StartStatus { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class C2G_LeaveRoomRequest : AMessage, IRequest
    {
        public static C2G_LeaveRoomRequest Create(bool autoReturn = true)
        {
            var c2G_LeaveRoomRequest = MessageObjectPool<C2G_LeaveRoomRequest>.Rent();
            c2G_LeaveRoomRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2G_LeaveRoomRequest.SetIsPool(false);
            }
            
            return c2G_LeaveRoomRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            RoomId = default;
            MatchId = default;
            JoinOrder = default;
            RequestId = default;
            MessageObjectPool<C2G_LeaveRoomRequest>.Return(this);
        }

        public void CopyTo(ref C2G_LeaveRoomRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.RoomId = RoomId;
            other.MatchId = MatchId;
            other.JoinOrder = JoinOrder;
            other.RequestId = RequestId;

        }

        public C2G_LeaveRoomRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_LeaveRoomRequest; } 
        [ProtoIgnore]
        public G2C_LeaveRoomResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public long RoomId { get; set; }
        [ProtoMember(2)]
        public long MatchId { get; set; }
        [ProtoMember(3)]
        public uint JoinOrder { get; set; }
        [ProtoMember(4)]
        public ulong RequestId { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_LeaveRoomResponse : AMessage, IResponse
    {
        public static G2C_LeaveRoomResponse Create(bool autoReturn = true)
        {
            var g2C_LeaveRoomResponse = MessageObjectPool<G2C_LeaveRoomResponse>.Rent();
            g2C_LeaveRoomResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_LeaveRoomResponse.SetIsPool(false);
            }
            
            return g2C_LeaveRoomResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            RoomId = default;
            MatchId = default;
            MessageObjectPool<G2C_LeaveRoomResponse>.Return(this);
        }

        public void CopyTo(ref G2C_LeaveRoomResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.RoomId = RoomId;
            other.MatchId = MatchId;

        }

        public G2C_LeaveRoomResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_LeaveRoomResponse; } 
        [ProtoMember(3)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public long RoomId { get; set; }
        [ProtoMember(2)]
        public long MatchId { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class C2G_CloseSettlementRequest : AMessage, IRequest
    {
        public static C2G_CloseSettlementRequest Create(bool autoReturn = true)
        {
            var c2G_CloseSettlementRequest = MessageObjectPool<C2G_CloseSettlementRequest>.Rent();
            c2G_CloseSettlementRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                c2G_CloseSettlementRequest.SetIsPool(false);
            }
            
            return c2G_CloseSettlementRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            RoomId = default;
            MatchId = default;
            RequestId = default;
            MessageObjectPool<C2G_CloseSettlementRequest>.Return(this);
        }

        public void CopyTo(ref C2G_CloseSettlementRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.RoomId = RoomId;
            other.MatchId = MatchId;
            other.RequestId = RequestId;

        }

        public C2G_CloseSettlementRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.C2G_CloseSettlementRequest; } 
        [ProtoIgnore]
        public G2C_CloseSettlementResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public long RoomId { get; set; }
        [ProtoMember(2)]
        public long MatchId { get; set; }
        [ProtoMember(3)]
        public ulong RequestId { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_CloseSettlementResponse : AMessage, IResponse
    {
        public static G2C_CloseSettlementResponse Create(bool autoReturn = true)
        {
            var g2C_CloseSettlementResponse = MessageObjectPool<G2C_CloseSettlementResponse>.Rent();
            g2C_CloseSettlementResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_CloseSettlementResponse.SetIsPool(false);
            }
            
            return g2C_CloseSettlementResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            MatchId = default;
            if (Room != null)
            {
                Room.Dispose();
                Room = null;
            }
            MessageObjectPool<G2C_CloseSettlementResponse>.Return(this);
        }

        public void CopyTo(ref G2C_CloseSettlementResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.MatchId = MatchId;
            other.Room = Room?.DeepCopy();

        }

        public G2C_CloseSettlementResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_CloseSettlementResponse; } 
        [ProtoMember(3)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public RoomView Room { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_RoomStateChanged : AMessage, IMessage
    {
        public static G2C_RoomStateChanged Create(bool autoReturn = true)
        {
            var g2C_RoomStateChanged = MessageObjectPool<G2C_RoomStateChanged>.Rent();
            g2C_RoomStateChanged.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_RoomStateChanged.SetIsPool(false);
            }
            
            return g2C_RoomStateChanged;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            if (Room != null)
            {
                Room.Dispose();
                Room = null;
            }
            MessageObjectPool<G2C_RoomStateChanged>.Return(this);
        }

        public void CopyTo(ref G2C_RoomStateChanged other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.Room = Room?.DeepCopy();

        }

        public G2C_RoomStateChanged DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_RoomStateChanged; } 
        [ProtoMember(1)]
        public RoomView Room { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_MatchFinished : AMessage, IMessage
    {
        public static G2C_MatchFinished Create(bool autoReturn = true)
        {
            var g2C_MatchFinished = MessageObjectPool<G2C_MatchFinished>.Rent();
            g2C_MatchFinished.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_MatchFinished.SetIsPool(false);
            }
            
            return g2C_MatchFinished;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            if (Settlement != null)
            {
                Settlement.Dispose();
                Settlement = null;
            }
            MessageObjectPool<G2C_MatchFinished>.Return(this);
        }

        public void CopyTo(ref G2C_MatchFinished other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.Settlement = Settlement?.DeepCopy();

        }

        public G2C_MatchFinished DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_MatchFinished; } 
        [ProtoMember(1)]
        public SettlementView Settlement { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_SessionReplaced : AMessage, IMessage
    {
        public static G2C_SessionReplaced Create(bool autoReturn = true)
        {
            var g2C_SessionReplaced = MessageObjectPool<G2C_SessionReplaced>.Rent();
            g2C_SessionReplaced.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_SessionReplaced.SetIsPool(false);
            }
            
            return g2C_SessionReplaced;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            Reason = default;
            MessageObjectPool<G2C_SessionReplaced>.Return(this);
        }

        public void CopyTo(ref G2C_SessionReplaced other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.Reason = Reason;

        }

        public G2C_SessionReplaced DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_SessionReplaced; } 
        [ProtoMember(1)]
        public uint Reason { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2C_AccountBalanceChanged : AMessage, IMessage
    {
        public static G2C_AccountBalanceChanged Create(bool autoReturn = true)
        {
            var g2C_AccountBalanceChanged = MessageObjectPool<G2C_AccountBalanceChanged>.Rent();
            g2C_AccountBalanceChanged.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2C_AccountBalanceChanged.SetIsPool(false);
            }
            
            return g2C_AccountBalanceChanged;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            PlayerId = default;
            Balance = default;
            MessageObjectPool<G2C_AccountBalanceChanged>.Return(this);
        }

        public void CopyTo(ref G2C_AccountBalanceChanged other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.PlayerId = PlayerId;
            other.Balance = Balance;

        }

        public G2C_AccountBalanceChanged DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return OuterOpcode.G2C_AccountBalanceChanged; } 
        [ProtoMember(1)]
        public long PlayerId { get; set; }
        [ProtoMember(2)]
        public long Balance { get; set; }
    }
}