"""One invented Mermaid diagram of each kind Azure DevOps draws in a wiki, and some the app shows as text (make_wiki.py)."""

KINDS = {
    "Flowchart": """graph TD
    A[Order placed] --> B{Paid?}
    B -->|Yes| C(Pack the order)
    B -->|No| D([Send a reminder])
    D -.-> B
    C ==> E[(Stock)]
    C --> F((Sent))
    subgraph Warehouse
        C
        E
    end
    F --- G>Note to the customer]
    F --> H{{Follow up}}
    H --> I[/Report/]
""",
    "Flowchart of two groups": """flowchart LR
    subgraph EXT[Outside]
        U[Customers]
        O[Sign-in/OIDC/Federation]
        S[Text message service]
        N[Map geocoding]
        G[Address validation service]
        LM[National place names]
        X[Mail delivery reports service]
        AI[Cloud application insights]
        E[Receiver of an email]
    end

    subgraph INT[Inside]
        F[Frontend]
        A[Orders API]
        D[SQL Server]
        W[Worker]
        M[SMTP server in our net]
        L[Internal log server]
    end

    U --> F
    F --> A
    A --> D
    W --> D
    A --> O
    W --> M
    M --> E
    W --> S
    A --> N
    A --> G
    A --> LM
    W --> X
    A --> AI
    W --> AI
    A --> L
    W --> L
""",
    "Flowchart with links back": """flowchart LR;
 WP[Shop plugin] -->|Starts CRON| CRON[CRON job]
 CRON -->|SIGN IN & TOKEN| API[Orders API]
 API -->|Reads JSON| PROCESS[Work on and save orders]
 PROCESS -->|Saves one order at a time| STORAGE[Kept in Uploads]
 CRON -->|Imports 50 orders every 5 minutes| CHECK{MORE IN UPLOADS}
 CHECK -->|TRUE - GO ON| CRON
 CHECK -->|FALSE - READ ALL AGAIN| CRON
""",
    "Sequence diagram": """sequenceDiagram
    autonumber
    actor C as Customer
    participant S as Shop
    participant P as Payments
    C->>+S: Place the order
    S->>+P: Reserve the amount
    alt Enough money
        P-->>-S: Reserved
    else Declined
        P--xS: Declined
    end
    loop Every minute
        S->>S: Check the stock
    end
    Note over S,P: Both keep the order's number
    S-->>-C: Confirmed
""",
    "Gantt chart": """gantt
    title Release plan
    dateFormat YYYY-MM-DD
    section Build
    Search page      :done, a1, 2026-01-05, 10d
    Order page       :active, a2, after a1, 7d
    section Test
    Try it out       :crit, b1, after a2, 5d
    Release          :milestone, m1, after b1, 0d
""",
    "Gantt chart, by week": """gantt
    title Sprints
    dateFormat  YYYY-MM-DD
    axisFormat  Week %W
    section Sprint 1
    Coding               :s1code, 2026-05-04, 14d
    Testing (only fixes) :crit, s1test, 2026-05-18, 7d
    Freeze 2.0.0         :milestone, done, 2026-05-18, 0d
    To production        :milestone, crit, 2026-05-25, 0d
""",
    "Class diagram": """classDiagram
    class Order {
        +Guid Id
        -decimal total
        +Pay(amount) bool
        #Cancel()* void
    }
    class Customer {
        <<interface>>
        +string Name
    }
    Customer "1" --> "0..*" Order : places
    Order *-- OrderLine
    Order o-- Address
    RushOrder --|> Order
    Order ..|> IPayable
    Order ..> Clock : uses
""",
    "State diagram": """stateDiagram-v2
    [*] --> Placed
    Placed --> Paid : payment arrives
    Paid --> Sent
    state Paid {
        [*] --> Packing
        Packing --> Ready
    }
    state check <<choice>>
    Sent --> check
    check --> Delivered : signed
    check --> Returned : refused
    Delivered --> [*]
    note right of Placed : Kept for a week
""",
    "User journey": """journey
    title Buying a lamp
    section Find
      Search the shop: 5: Customer
      Compare lamps: 3: Customer, Friend
    section Buy
      Pay: 2: Customer
      Get the receipt: 4: Customer, Shop
""",
    "Pie chart": """pie showData
    title Orders by channel
    "Web" : 62
    "Phone" : 23
    "Shop" : 15
""",
    "Requirement diagram": """requirementDiagram
    requirement order_req {
    id: 1
    text: An order is kept for ten years.
    risk: high
    verifymethod: test
    }
    element order_store {
    type: database
    }
    order_store - satisfies -> order_req
""",
    "Git graph": """gitGraph
    commit id: "Start"
    commit id: "Search page"
    commit id: "Fix a price"
    branch release/1.0 order: 2
    commit id: "Notes 1.0" tag: "v1.0.0"
    checkout main
    branch search order: 1
    commit
    commit id: "Search by name"
    checkout main
    commit id: "Faster start"
    merge search id: "Search"
    branch release/1.1 order: 3
    commit id: "Notes 1.1" tag: "v1.1.0"
    checkout release/1.0
    commit id: "Hotfix" type: HIGHLIGHT tag: "v1.0.1"
    checkout release/1.1
    cherry-pick id: "Hotfix" tag: "v1.1.1"
    checkout main
    cherry-pick id: "Hotfix"
    commit id: "Next"
""",
    "Git graph, down": """gitGraph TB:
    commit id: "Orders" tag: "v2.0.0"
    branch develop
    commit id: "New address form"
    branch feature/export
    commit id: "Export to a file" type: HIGHLIGHT
    checkout develop
    commit id: "Try a new library" type: REVERSE
    merge feature/export
    checkout main
    commit id: "Fix a date" tag: "v2.0.1" tag: "latest"
    checkout develop
    cherry-pick id: "Fix a date"
    checkout main
    merge develop id: "All of it" tag: "v2.1.0"
""",
    "Entity relationship diagram": """erDiagram
    CUSTOMER ||--o{ ORDER : places
    ORDER ||--|{ ORDER_LINE : contains
    CUSTOMER }|..|{ ADDRESS : uses
    CUSTOMER {
        string name
        int number PK
    }
    ORDER {
        int id PK
        int customer FK
    }
""",
    "Timeline": """timeline
    title The shop's history
    section Start
        2023 : First order
             : First hire
        2024 : Phone orders
    section Growth
        2025 : Second warehouse
""",
}

# Heading: a diagram the app shows as its text, each for another reason.
AS_TEXT = {
    "A kind the app does not draw": """mindmap
  Shop
    Orders
    Billing
""",
    "Work that ends without a start": """sequenceDiagram
    Customer->>Shop: Place the order
    deactivate Shop
""",
    "A link's end the app lacks": """graph LR
    Cart --x Order
""",
    "A line nobody knows": """sequenceDiagram
    Customer->>Shop: Place the order
    frobnicate the order
    Shop-->>Customer: Confirmed
""",
    "A label that is never closed": """graph LR
    Cart[The cart --> Order
""",
}
