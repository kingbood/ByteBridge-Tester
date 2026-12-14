import {env} from "cloudflare:workers"
import {getChatGPTUser} from "../../chatgpt-auth"
import {connect} from "./proxy"
export const dynamic="force-dynamic"
export async function POST(req){return connect(req,env,await getChatGPTUser())}
