using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using UnityEngine;

namespace BtrDrivable
{
    // Soft reflection bridge to PitFireTeam. No compile-time dependency: if the mod is absent every call is a harmless no-op.
    internal static class PitTeamBridge
    {
        internal sealed class FollowerHandle
        {
            public object Raw;
            public BotOwner Bot;
            public Player Player;
        }

        private static bool _resolved;
        private static MethodInfo _getFollowers;
        private static MethodInfo _getBot;
        private static MethodInfo _getBoss;
        private static FieldInfo _realPlayerField;
        private static MethodInfo _setMoveToPoint;
        private static MethodInfo _setRegroup;
        private static MethodInfo _tryGetActiveCommand;
        private static Type _commandEnumType;

        private static void Resolve()
        {
            if (_resolved) return;
            _resolved = true;
            try
            {
                Type bossPlayers = null;
                Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < asms.Length && bossPlayers == null; i++)
                {
                    try { bossPlayers = asms[i].GetType("pitTeam.Modules.BossPlayers", false); }
                    catch { }
                }
                if (bossPlayers == null) return;
                _getFollowers = bossPlayers.GetMethod("GetFollowers", BindingFlags.Public | BindingFlags.Static);

                Type followerType = null;
                try
                {
                    MethodInfo gf = _getFollowers;
                    if (gf != null)
                    {
                        Type rt = gf.ReturnType;
                        if (rt.IsGenericType && rt.GetGenericArguments().Length > 0) followerType = rt.GetGenericArguments()[0];
                    }
                }
                catch { }
                if (followerType == null)
                {
                    foreach (Assembly asm in asms)
                    {
                        try { followerType = asm.GetType("pitTeam.Components.BotFollowerPlayer", false); }
                        catch { }
                        if (followerType != null) break;
                    }
                }
                if (followerType == null) return;

                _getBot = followerType.GetMethod("GetBot", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                _getBoss = followerType.GetMethod("GetBoss", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                _setMoveToPoint = followerType.GetMethod("SetMoveToPoint", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(Vector3), typeof(float) }, null);
                _setRegroup = followerType.GetMethod("SetRegroup", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(float), typeof(bool), typeof(bool) }, null);

                MethodInfo tryCmd = followerType.GetMethod("TryGetActiveCommand", BindingFlags.Public | BindingFlags.Instance);
                if (tryCmd != null)
                {
                    ParameterInfo[] ps = tryCmd.GetParameters();
                    if (ps.Length == 2)
                    {
                        _tryGetActiveCommand = tryCmd;
                        _commandEnumType = ps[0].ParameterType;
                    }
                }

                if (_getBoss != null)
                {
                    Type bossType = _getBoss.ReturnType;
                    if (bossType != null)
                        _realPlayerField = bossType.GetField("realPlayer", BindingFlags.Public | BindingFlags.Instance);
                }
            }
            catch (Exception e)
            {
                BtrDrivablePlugin.LogOnce("pit-resolve", e);
            }
        }

        internal static List<FollowerHandle> GetFollowersOf(Player bossPlayer)
        {
            var result = new List<FollowerHandle>();
            if (bossPlayer == null) return result;
            Resolve();
            if (_getFollowers == null || _getBot == null || _getBoss == null || _realPlayerField == null) return result;
            try
            {
                var rawList = _getFollowers.Invoke(null, null) as IEnumerable;
                if (rawList == null) return result;
                foreach (object raw in rawList)
                {
                    if (raw == null) continue;
                    try
                    {
                        object boss = _getBoss.Invoke(raw, null);
                        if (boss == null) continue;
                        var realPlayer = _realPlayerField.GetValue(boss) as Player;
                        if (!ReferenceEquals(realPlayer, bossPlayer)) continue;
                        var bot = _getBot.Invoke(raw, null) as BotOwner;
                        if (bot == null) continue;
                        var player = bot.GetPlayer;
                        if (player == null) continue;
                        result.Add(new FollowerHandle { Raw = raw, Bot = bot, Player = player });
                    }
                    catch { }
                }
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("pit-followers", e); }
            return result;
        }

        internal static bool SetMoveToPoint(object follower, Vector3 target, float duration)
        {
            Resolve();
            if (follower == null || _setMoveToPoint == null) return false;
            try
            {
                _setMoveToPoint.Invoke(follower, new object[] { target, duration });
                return true;
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("pit-move", e); return false; }
        }

        internal static bool SetRegroup(object follower, float duration, bool tight = true)
        {
            Resolve();
            if (follower == null || _setRegroup == null) return false;
            try
            {
                _setRegroup.Invoke(follower, new object[] { duration, tight, false });
                return true;
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("pit-regroup", e); return false; }
        }

        internal static bool IsMovingToPoint(object follower, out Vector3 target)
        {
            target = Vector3.zero;
            Resolve();
            if (follower == null || _tryGetActiveCommand == null) return false;
            try
            {
                object cmd = _commandEnumType != null ? Activator.CreateInstance(_commandEnumType) : null;
                object[] args = { cmd, Vector3.zero };
                if (_tryGetActiveCommand.Invoke(follower, args) is bool ok && ok)
                {
                    target = (Vector3)args[1];
                    return Convert.ToInt32(args[0]) == 2; // FollowerCommandType.MoveToPoint
                }
            }
            catch { }
            return false;
        }
    }
}
