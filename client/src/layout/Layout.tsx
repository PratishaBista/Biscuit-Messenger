import type { ReactNode } from "react";
import { APP_NAME } from "../lib/app";

interface LayoutProps {
    children: ReactNode;
    /** Small window in the middle of the screen (auth forms). */
    centered?: boolean;
    /** Wide window that fills the viewport height (the chat screen). */
    fill?: boolean;
}

function WindowFrame({ children, fill }: { children: ReactNode; fill?: boolean }) {
    return (
        <div className={`app-window w-full shadow-[8px_8px_0px_0px_rgba(0,0,0,0.2)] ${fill ? "h-full flex flex-col" : ""}`}>
            <div className="title-bar shrink-0">
                <span className="uppercase">{APP_NAME}</span>
            </div>
            <div className={fill ? "flex-1 min-h-0 p-2 md:p-3" : "p-6 md:p-10"}>
                {children}
            </div>
        </div>
    );
}

export function Layout({ children, centered, fill }: LayoutProps) {
    if (centered) {
        return (
            <div className="min-h-screen flex flex-col items-center justify-center p-4">
                <main className="w-full max-w-lg">
                    <WindowFrame>{children}</WindowFrame>
                </main>
            </div>
        );
    }

    if (fill) {
        return (
            <div className="h-dvh p-2 md:p-6">
                <main className="h-full max-w-6xl mx-auto">
                    <WindowFrame fill>{children}</WindowFrame>
                </main>
            </div>
        );
    }

    return (
        <div className="min-h-screen p-4 md:p-12">
            <main className="app-container">
                <WindowFrame>{children}</WindowFrame>
            </main>
        </div>
    );
}
