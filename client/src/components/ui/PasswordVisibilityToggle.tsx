interface PasswordVisibilityToggleProps {
    isVisible: boolean;
    onToggle: () => void;
}

export function PasswordVisibilityToggle({ isVisible, onToggle }: PasswordVisibilityToggleProps) {
    return (
        <button
            type="button"
            onClick={onToggle}
            className="absolute right-0 top-0 bottom-0 px-3 flex items-center h-full active:opacity-70 transition-opacity"
            title={isVisible ? "Hide Password" : "Show Password"}
        >
            <svg width="24" height="12" viewBox="0 0 24 12" fill="none" xmlns="http://www.w3.org/2000/svg" className="pixelated">
                <rect x="2" y="4" width="20" height="4" fill="currentColor" />
                <rect x="4" y="2" width="16" height="8" fill="currentColor" />
                <rect x="8" y="0" width="8" height="12" fill="currentColor" />

                <rect x="4" y="4" width="16" height="4" fill="white" />
                <rect x="8" y="2" width="8" height="8" fill="white" />

                <rect x="10" y="4" width="4" height="4" fill={isVisible ? "#79C39F" : "black"} />

                {!isVisible && (
                    <rect x="4" y="10" width="16" height="2" fill="black" transform="rotate(-15 12 6)" />
                )}
            </svg>
        </button>
    );
}
