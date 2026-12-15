import { Link } from "react-router-dom";
import { Layout } from "../layout/Layout";
import { APP_NAME } from "../lib/app";

export default function Home() {
    return (
        <Layout centered>
            <div className="flex flex-col items-center gap-8 text-center">
                <div className="bevel-inset p-1">
                    <img src="/meow.jpg" alt="" className="size-36 object-cover" />
                </div>

                <div className="space-y-4">
                    <h1 className="text-2xl">{APP_NAME}</h1>
                    <p className="text-2xl text-text-muted">Chat and call your friends, right in the browser.</p>
                </div>

                {/* The chat route sends anyone who isn't signed in to the login page. */}
                <Link to="/chat" className="w-full btn btn-primary h-12 text-lg flex items-center justify-center">
                    Enter chat
                </Link>
            </div>
        </Layout>
    );
}
