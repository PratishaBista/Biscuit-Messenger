import type { FC } from "react";

interface UserAvatarProps {
    src?: string | null;
    name: string;
    className?: string;
    size?: number;
}

const avatarColors = [
    "bg-[#FF5C5C]", // Red
    "bg-[#5CFF5C]", // Green
    "bg-[#5C5CFF]", // Blue
    "bg-[#AFE2E5]", // Teal
    "bg-[#FFD700]", // Gold
    "bg-[#FF69B4]", // Pink
    "bg-[#C0C0C0]", // Silver
];

export const UserAvatar: FC<UserAvatarProps> = ({ src, name, className = "", size = 48 }) => {
    if (src && src.trim() !== "" && src !== "null") {
        return (
            <div
                className={`bevel-inset overflow-hidden ${className}`}
                style={{ width: size, height: size }}
            >
                <img src={src} alt={name} className="w-full h-full object-cover pixelated" />
            </div>
        );
    }

    const colorIndex = name.split("").reduce((acc, char) => acc + char.charCodeAt(0), 0) % avatarColors.length;
    const initial = name.charAt(0).toUpperCase();

    return (
        <div
            className={`flex items-center justify-center bevel-inset text-black ${avatarColors[colorIndex]} ${className}`}
            style={{
                width: size,
                height: size,
                fontFamily: "'Press Start 2P', system-ui",
                fontSize: size * 0.4,
            }}
        >
            {initial}
        </div>
    );
};
