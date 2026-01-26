import type { ReactNode } from "react";

interface LayoutProps {
    children: ReactNode;
    centered?: boolean;
}

export function Layout({ children, centered }: LayoutProps) {
    const windowFrame = (
        <div className="app-window w-full shadow-[8px_8px_0px_0px_rgba(0,0,0,0.2)]">
            <div className="title-bar">
                <span>CHANNEL_CHAT.EXE</span>
            </div>
            <div className="p-6 md:p-10">
                {children}
            </div>
        </div>
    );

    if (centered) {
        return (
            <div className="min-h-screen flex flex-col items-center justify-center p-4">
                <main className="w-full max-w-lg">
                    {windowFrame}
                </main>
            </div>
        );
    }

    return (
        <div className="min-h-screen p-4 md:p-12">
            <main className="app-container">
                {windowFrame}
            </main>
        </div>
    );
}
