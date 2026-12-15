import { Outlet } from "react-router-dom";
import { CallOverlay } from "../../components/call/CallOverlay";
import { CallProvider } from "../../context/CallContext";
import { ChatProvider } from "../../context/ChatContext";
import { Layout } from "../../layout/Layout";

/** Shared by every signed-in page, so moving between them keeps the connection open and calls still ring. */
export default function ChatShell() {
    return (
        <Layout fill>
            <ChatProvider>
                <CallProvider>
                    <Outlet />
                    <CallOverlay />
                </CallProvider>
            </ChatProvider>
        </Layout>
    );
}
