import GlassCard from '../components/GlassCard';
import StatusBadge from '../components/StatusBadge';
import { useData } from '../DataContext';
import { Trophy, Zap, Target, Award, Star, Lock, Shield, Flame, Clock, Search, FileCheck, HardDrive, Sparkles, Crown, Gem, Rocket } from 'lucide-react';

const iconMap = {
  Trophy, Zap, Target, Award, Star, Shield, Flame, Clock, Search,
  FileCheck, HardDrive, Sparkles, Crown, Gem, Rocket, Lock,
};

const defaultBadges = [
  { name: 'First Scan', icon: Target, color: '#00D4FF', unlocked: true },
  { name: 'Space Saver', icon: Award, color: '#00E5A0', unlocked: true },
  { name: 'Speed Demon', icon: Zap, color: '#FFD93D', unlocked: true },
  { name: 'AI Master', icon: Star, color: '#7B61FF', unlocked: false },
  { name: 'Perfectionist', icon: Trophy, color: '#EA4D9B', unlocked: false },
  { name: 'Data Wizard', icon: Star, color: '#00D4FF', unlocked: false },
];

const defaultActivities = [
  { date: '2026-03-05', description: 'Completed daily mission', xp: '+50 XP' },
  { date: '2026-03-05', description: 'Unlocked "Space Saver"', xp: '+100 XP' },
  { date: '2026-03-04', description: 'Scanned 1000 files', xp: '+25 XP' },
  { date: '2026-03-04', description: '7-day streak maintained', xp: '+75 XP' },
  { date: '2026-03-03', description: 'Reclaimed 10GB space', xp: '+50 XP' },
];

function getLevelSubtitle(level) {
  if (level >= 10) return "You've achieved legendary status!";
  if (level >= 7) return 'You are a true file management master!';
  if (level >= 5) return 'Your skills are truly impressive!';
  if (level >= 3) return "You're becoming a file management expert!";
  if (level >= 2) return 'Keep going, you are making great progress!';
  return 'Your journey has just begun!';
}

function resolveIcon(name) {
  return iconMap[name] || Trophy;
}

function formatTimestamp(ts) {
  if (!ts) return '';
  const d = new Date(ts);
  return isNaN(d.getTime()) ? String(ts) : d.toLocaleDateString('en-CA');
}

export default function Achievements() {
  const { profile, achievements: liveAchievements, xpFeed: liveFeed } = useData();

  const level = profile?.level || 1;
  const title = profile?.title || 'Explorer';
  const currentStreak = profile?.currentStreak || 0;
  const totalXp = profile?.totalXp || 0;
  const nextLevelXp = profile?.nextLevelXp || 100;
  const levelProgressPct = profile?.levelProgressPct || 0;

  const badges = liveAchievements && liveAchievements.length > 0
    ? liveAchievements.slice(0, 6).map((a) => ({
        name: a.name,
        icon: resolveIcon(a.icon),
        color: a.unlocked ? '#00D4FF' : '#5E6B8A',
        unlocked: a.unlocked,
        progressPct: a.progressPct,
      }))
    : defaultBadges;

  const unlockedCount = liveAchievements && liveAchievements.length > 0
    ? liveAchievements.filter((a) => a.unlocked).length
    : 12;

  const activities = liveFeed && liveFeed.length > 0
    ? liveFeed.map((f) => ({
        date: formatTimestamp(f.timestamp),
        description: f.action + (f.reason ? ` - ${f.reason}` : ''),
        xp: `+${f.xp} XP`,
      }))
    : defaultActivities;
  return (
    <div className="overflow-y-auto p-6 grid-glow">
      {/* Header */}
      <div className="mb-8">
        <h1 className="text-3xl font-bold text-[#F0F4FF] flex items-center gap-3">
          <Trophy className="text-[#F0F4FF]" />
          Achievements
        </h1>
        <p className="text-[#A8B4D0] mt-1">Track your progress and unlock rewards</p>
      </div>

      {/* Level Card */}
      <GlassCard className="p-6 mb-8">
        <div className="flex items-center gap-6 mb-6">
          {/* Level Circle */}
          <div className="w-20 h-20 rounded-full bg-gradient-to-br from-[#00D4FF] to-[#7B61FF] flex flex-col items-center justify-center flex-shrink-0">
            <span className="text-4xl font-bold text-white leading-none">{level}</span>
            <span className="text-xs text-white opacity-80">LEVEL</span>
          </div>
          {/* Level Info */}
          <div>
            <h2 className="text-2xl font-bold text-[#F0F4FF]">Level {level}: {title}</h2>
            <p className="text-[#A8B4D0] mt-1">{getLevelSubtitle(level)}</p>
            <StatusBadge variant="gold" className="mt-2">
              <Zap size={12} />
              {currentStreak} Day Streak
            </StatusBadge>
          </div>
        </div>

        {/* Progress Bar */}
        <div className="mb-6">
          <div className="flex justify-between items-center mb-2">
            <span className="text-sm text-[#A8B4D0]">Progress to Level {level + 1}</span>
            <span className="text-[#00E5A0] font-semibold text-sm">{totalXp} / {nextLevelXp} XP</span>
          </div>
          <div className="h-3 bg-[#141B2D] rounded-full overflow-hidden">
            <div
              className="h-full bg-gradient-to-r from-[#00E5A0] to-[#00D4FF] rounded-full"
              style={{ width: `${levelProgressPct}%` }}
            />
          </div>
        </div>

        {/* Stats Grid */}
        <div className="grid grid-cols-3 gap-4 mt-6">
          <div className="bg-[rgba(20,27,45,0.5)] p-3 rounded-xl text-center">
            <div className="text-2xl font-bold text-[#00D4FF]">{unlockedCount}</div>
            <div className="text-xs text-[#A8B4D0] mt-1">Total Achievements</div>
          </div>
          <div className="bg-[rgba(20,27,45,0.5)] p-3 rounded-xl text-center">
            <div className="text-2xl font-bold text-[#00D4FF]">{totalXp.toLocaleString()}</div>
            <div className="text-xs text-[#A8B4D0] mt-1">Total XP</div>
          </div>
          <div className="bg-[rgba(20,27,45,0.5)] p-3 rounded-xl text-center">
            <div className="text-2xl font-bold text-[#00D4FF]">{currentStreak}</div>
            <div className="text-xs text-[#A8B4D0] mt-1">Current Streak</div>
          </div>
        </div>
      </GlassCard>

      {/* Hall of Prestige */}
      <div className="mb-8">
        <h2 className="text-xl font-bold text-[#F0F4FF] flex items-center gap-2 mb-4">
          <Trophy size={20} />
          Hall of Prestige
        </h2>
        <div className="grid grid-cols-6 gap-4">
          {badges.map((badge) => {
            const Icon = badge.icon;
            return (
              <GlassCard key={badge.name} className="p-5 text-center" hover>
                {badge.unlocked ? (
                  <>
                    <div
                      className="w-20 h-20 rounded-full mx-auto mb-3 flex items-center justify-center"
                      style={{
                        background: `linear-gradient(135deg, ${badge.color}, ${badge.color}DD)`,
                        boxShadow: '0 0 30px rgba(0,212,255,0.3)',
                      }}
                    >
                      <Icon size={32} className="text-white" />
                    </div>
                    <div className="text-sm font-semibold text-[#F0F4FF] mb-2">{badge.name}</div>
                    <StatusBadge variant="success">Unlocked</StatusBadge>
                  </>
                ) : (
                  <>
                    <div className="w-20 h-20 rounded-full mx-auto mb-3 flex items-center justify-center bg-[#141B2D] opacity-40">
                      <Lock size={32} className="text-[#5E6B8A]" />
                    </div>
                    <div className="text-sm font-semibold text-[#5E6B8A] mb-2">{badge.name}</div>
                    {badge.progressPct != null && (
                      <div className="w-full h-1.5 bg-[#141B2D] rounded-full overflow-hidden mb-2">
                        <div
                          className="h-full bg-gradient-to-r from-[#5E6B8A] to-[#A8B4D0] rounded-full"
                          style={{ width: `${badge.progressPct}%` }}
                        />
                      </div>
                    )}
                    <StatusBadge variant="info" className="opacity-40">Locked</StatusBadge>
                  </>
                )}
              </GlassCard>
            );
          })}
        </div>
      </div>

      {/* Recent XP Activity */}
      <GlassCard className="p-6">
        <h2 className="text-xl font-bold text-[#F0F4FF] flex items-center gap-2 mb-4">
          <Star size={20} />
          Recent XP Activity
        </h2>
        <div>
          {activities.map((activity, index) => (
            <div
              key={index}
              className={`flex justify-between items-center py-3 ${
                index < activities.length - 1 ? 'border-b border-[rgba(42,53,85,0.5)]' : ''
              }`}
            >
              <div>
                <div className="text-xs text-[#5E6B8A]">{activity.date}</div>
                <div className="text-sm text-[#A8B4D0]">{activity.description}</div>
              </div>
              <StatusBadge variant="success">{activity.xp}</StatusBadge>
            </div>
          ))}
        </div>
      </GlassCard>
    </div>
  );
}
